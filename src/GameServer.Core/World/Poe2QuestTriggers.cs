using System.Text.RegularExpressions;

namespace GameServer.Core.World;

/// <summary>
/// The Act 1 quest triggers the game data does not spell out as rows the server reads elsewhere (wave 97, the Act 1
/// quest audit): which NPCs are created transitioned for which flag, the "seen" flag a boss sets when its fight starts,
/// and the NPCTalk script calls the server carries out (EnableWaypoint, AreaTransitionTo, ForceInteractWithNPC).
/// </summary>
public static class Poe2QuestTriggers
{
    /// <summary>The NPC types whose Transitionable follows a quest flag: created transitioned (state 2) when the player
    /// has the flag, untransitioned (1) otherwise. From their .ot client scripts (build 26744644):
    /// <list type="bullet">
    /// <item>Renly.ot: create_untransitioned hides him (DisableRendering, HideMinimapIcon ...), create_transitioned shows
    /// him at the forge and hides RenlyIntro. RenlyIntro.ot: create_transitioned sets its "hide" state; its
    /// Positioned unblock_quest_flag and Renly's block_quest_flag are Met-Renly, so meeting him is the switch. Untransitioned
    /// the camp had no blacksmith at the forge for "Talk to the Blacksmith" (live 2026-11-29).</item>
    /// <item>Una.ot and UnaAfterHealHoodedMentor.ot: untransitioned she idles without her lute
    /// (idle_relaxed_nolute_01), transitioned with it; her NPCTalk row 16 (UnaLuteQuestDeliveredLute) runs
    /// DirtyTransition().</item>
    /// <item>HoodedMentorOldForestInTree.ot: the Hooded One in the Tree of Souls; create_transitioned hides him once
    /// released (TreeOfSoulsMentorReleased: the Rune Spikes used).</item>
    /// <item>HoodedMentorOldForest.ot (the fallen one, on the ground once released): its create_untransitioned is the
    /// only event that hides him (DisableRendering) and nothing created afterwards shows him again
    /// (create_state_released_1 lays him down and hides him only with visible 0), so a visit after the release must
    /// create him transitioned, as his on_transition (SetStateTo(released, 1)) says the release is his transition.
    /// create_transitioned's <c>controller.IfState( questcomplete, … )</c> names an object variable the server sets
    /// (his Preload's HoodedMentorController, a server-spawned object whose own client part sets <c>this.mentor</c>);
    /// unset, the call is GEAL's "Attempted to call a function on an empty value" (interpreter 0x142704ca0, thrown as
    /// GEAL::FuncError, ThrowInfo 0x143a165a8), which the client catches and logs ("Error executing GEAL on {}: {}",
    /// catch funclet 0x142e552d0) and carries on: he still lies there (create_state_released_1's idle_laying_01).</item>
    /// </list></summary>
    public static readonly IReadOnlyDictionary<string, string> TransitionFlags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Metadata/NPC/Four_Act1/Renly"] = "Met-Renly",
        ["Metadata/NPC/Four_Act1/RenlyIntro"] = "Met-Renly",
        ["Metadata/NPC/Four_Act1/Una"] = "UnaLuteQuestDeliveredLute",
        ["Metadata/NPC/Four_Act1/UnaAfterHealHoodedMentor"] = "UnaLuteQuestDeliveredLute",
        ["Metadata/NPC/Four_Act1/HoodedMentorOldForestInTree"] = "TreeOfSoulsMentorReleased",
        ["Metadata/NPC/Four_Act1/HoodedMentorOldForest"] = "TreeOfSoulsMentorReleased",
        // Wave 103 (Act 2/3 types, served only with Game_POE2_LATER_ACTS=1). OswaldZigguratEncampment.ot hides him
        // untransitioned (as Renly) and its "Introduction" option (OswaldG3IntroSeen) runs DirtyTransition(); the
        // caravan's MarakethMatriarchWalk.ot hides her transitioned (she walks to the council) after "Earning Passage
        // Reward" (MatriarchGatesRewardTaken, DirtyTransition()).
        ["Metadata/NPC/Four_Act3/OswaldZigguratEncampment"] = "OswaldG3IntroSeen",
        ["Metadata/NPC/Four_Act2/MarakethMatriarchWalk"] = "MatriarchGatesRewardTaken",
        // The same Asala at the council: MarakethMatriarchCouncil.ot's create_untransitioned hides her (DisableRendering,
        // DisableTargetable) and only her transition shows her, which the walking one gives her on arrival. Created
        // untransitioned on every later visit, she could not be asked to travel to Act 3 (NPCTalk 417).
        ["Metadata/NPC/Four_Act2/MarakethMatriarchCouncil"] = "MatriarchGatesRewardTaken",
        // Wave 102 (Game_POE2_QUEST_OBJECTS=1): Leitis leaves Ogham Village through a portal (her option 1's DirtyTransition).
        // The camp's bench (Renly's tools drawn on it) is Poe2Benches.WithTransitions' (wave 106, Game_POE2_BENCHES=1).
        [Poe2QuestObjects.Leitis] = "ExecutionerFemaleNPCReturnToClearfell",
        // The Water Goddess' "Ignite the Goddess": create_untransitioned disables its targeting, on_transition enables it, with
        // her plea (QuestStates 179 → 178).
        [Poe2LaterQuests.GoddessBurn] = Poe2LaterQuests.GoddessPlea,
        // 2026-12-04: the Cemetery arena's exit gate opens (on_transition open, create_transitioned idle_open) with the flag
        // its Positioned unblocks with (unblock_quest_flag_all BitterGuyDestroyed; Poe2QuestBlocking).
        [Poe2QuestBlocking.ArenaExitDoor] = "BitterGuyDestroyed",
        [Poe2QuestObjects.FreyaTotem] = Poe2QuestObjects.FreyaFreed,
        [Poe2QuestObjects.WaterwaysAltar] = "G3_2_2EntranceOpened",
        [Poe2QuestObjects.NavaliBody] = "NavaliCorpseActivated",
        [Poe2QuestObjects.HeartPlace] = Poe2QuestObjects.HeartPlaced,
        [Poe2QuestObjects.HeartDestroy] = Poe2QuestObjects.HeartDestroyed,
        [Poe2QuestObjects.SunkenDoor] = "G3_12EntranceOpened",
        [Poe2QuestObjects.SeaGate] = Poe2QuestObjects.SeaGateOpened,
        [Poe2QuestObjects.GatesGate1] = Poe2QuestObjects.FirstGateOpened,
        [Poe2QuestObjects.GatesGate2] = Poe2QuestObjects.SecondGateOpened,
    };

    /// <summary>The types whose transition the client itself plays when its flag comes during a visit: the server keeps the
    /// new state and sends nothing. The council's Asala: MarakethMatriarchWalk.ot's on_transition walks her there and then
    /// calls <c>globals.matriarch_council.Transition()</c>; created again at once, she would stand there before she walked.</summary>
    public static readonly IReadOnlySet<string> TransitionedByClient =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Metadata/NPC/Four_Act2/MarakethMatriarchCouncil" };

    /// <summary>The types the client shows by their transition alone, with the state (1 untransitioned, 2 transitioned) in
    /// which it does. Their "visible" says nothing about it: MarakethMatriarchCouncil.ot's create_state_visible_0 hides
    /// only the marker, and MarakethMatriarchWalk.ot reads no such state; both hide the figure in create_(un)transitioned.</summary>
    public static readonly IReadOnlyDictionary<string, byte> ShownInTransitionState = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase)
    {
        ["Metadata/NPC/Four_Act2/MarakethMatriarchCouncil"] = 2,
        ["Metadata/NPC/Four_Act2/MarakethMatriarchWalk"] = 1,
    };

    /// <summary>The part a type's Transitionable takes in <see cref="PlayedInPlace"/>.</summary>
    public const string Transition = "Transitionable";

    /// <summary>The types whose quest flag change the client plays from the object's own events when no dialogue
    /// option's script asks for it (<see cref="DirtyScript"/>), and which of their parts (a shared state, or
    /// <see cref="Transition"/>) it plays: an object already on the client gets a change of one of them in place (S→C
    /// 0x2f9 to its StateMachine and Transitionable) rather than being created again, which runs only the create_*
    /// events. Any other change creates the object again (a visible 0 that only a create_state_* event hides; RenlyIntro,
    /// whose on_transition walks a path of <c>next</c> markers the server does not set). From the .ot client scripts of
    /// build 26744644, the Tree of Souls' release (TreeOfSoulsMentorReleased, the third rune stake) and its stakes:
    /// <list type="bullet">
    /// <item>HoodedMentorOldForestInTree.ot: on_transition plays idle_tree_descend_01 and the interlude
    /// <c>A1_OldForest_ReleaseSin</c>, then hides him (create_transitioned only hides him).</item>
    /// <item>HoodedMentorOldForest.ot (the fallen one, NPCs row 301, the same room's line at (69, 52)): hidden and
    /// paused on idle_tree_descend_01 while untransitioned; on_state_released_1 shows him, plays idle_tree_descend_01
    /// and queues idle_laying_01; on_transition sets released 1. His visible 0 (TreeOfSoulsReturnToUnaInClearfell) has
    /// only create_state_released_1's IfState( visible, 0 … DisableRendering ): created again.</item>
    /// <item>Monsters/NPC/UnaTreeSummon.ot (the summoned Una): on_state_spikesused_1 (TreeOfSoulsRuneSpiked) says
    /// UnaTreeKeepGoing ("Good. Now the others!"); on_state_walk_1 (TreeOfSoulsMentorReleased) waits 5 s, says
    /// UnaNewWildMentorReleased and walks her to the kneeling Una (walk 2, kneel_01); created again, create_state_walk_1
    /// only hides her and no create event plays the line.</item>
    /// <item>HoodedMentorInjured.ot (the camp's injured Hooded One): his convulse 1 (UnaRingAnimationPlayed, "Use Ring")
    /// has no event of his own; UnaHoodedOneInjured's on_state_convulse_1 (sent in place by her option's
    /// DirtyStateMachine()) plays his convulse_01 through <c>this.hooded_one = FindClosestObject( …HoodedMentorInjured,
    /// 30 )</c>. Created again at that moment, he would drop it.</item>
    /// </list></summary>
    public static readonly IReadOnlyDictionary<string, string[]> PlayedInPlace = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["Metadata/NPC/Four_Act1/HoodedMentorOldForestInTree"] = [Transition],
        // Plunder's Point: on_state_activated_1 plays the plunger, on_state_expedition_detonated_1 the wall's explode_01.
        [Poe2Expedition.Detonator] = ["activated"],
        [Poe2Expedition.Wall] = ["expedition_detonated"],
        ["Metadata/NPC/Four_Act1/HoodedMentorOldForest"] = ["released", Transition],
        ["Metadata/NPC/Four_Act1/UnaTreeSummon"] = ["spikesused", "walk"],
        ["Metadata/NPC/Four_Act1/HoodedMentorInjured"] = ["convulse"],
        // The wounded man: on_state_active_1 plays his death (created again, create_state_active_1 only shows its end).
        [Poe2QuestObjects.WoundedMan] = ["active"],
        // The arena's exit gate: Lachlann's death (BitterGuyDestroyed) plays its on_transition `open` in the arena.
        [Poe2QuestBlocking.ArenaExitDoor] = [Transition],
        // The cinders: the plea arrives in a dialogue next to them, and their on_transition (EnableTargetable) is the
        // client's event for it; their .ot has no create_transitioned, so created again they would rely on the
        // Targetable default.
        [Poe2LaterQuests.GoddessBurn] = [Transition],
        // The Water Goddess: on_state_burned_1 plays her burn_01 (create_state_burned_1 only shows her charred).
        [Poe2LaterQuests.Goddesses[0]] = ["burned"], [Poe2LaterQuests.Goddesses[1]] = ["burned"], [Poe2LaterQuests.Goddesses[2]] = ["burned"],
        // The Cradle's scenes: the entrance, the transfer and the leaving are on_state_* events, the create_* ones only show
        // their ends.
        [Poe2QuestObjects.CradleSarcophagus] = ["active"],
        // The fall, and the urn's opening, are on_state_* events.
        [Poe2QuestObjects.HangingBody] = ["open"],
        [Poe2QuestObjects.Offering + "Fire"] = ["visible"],
        [Poe2QuestObjects.Offering + "Cold"] = ["visible"],
        [Poe2QuestObjects.Offering + "Lightning"] = ["visible"],
        // Her flames and her voice are on_state_activated_* events.
        [Poe2QuestObjects.JusticeStatue] = ["activated_left", "activated_right"],
        [Poe2QuestObjects.InnocenceCradle] = ["spawned", "targetable", "transfer", "portal"],
        [Poe2QuestObjects.HoodedMentorCradle] = ["spawned", "transfer", "portal"],
        [Poe2QuestObjects.HoodedMentorHarbour] = ["migraine"],
        [Poe2QuestObjects.CedrusPantheon] = ["spawned", "portal"],
        [Poe2QuestObjects.HoodedMentorPantheon] = ["spawned", "portal"],
        [Poe2QuestObjects.InnocenceTemple] = ["targetable", "free", "portal"],
        // Not talk_complete: created again with it, they are gone.
        [Poe2QuestObjects.Dreams[0].Cocoon] = ["usable", "activated"], [Poe2QuestObjects.Dreams[0].Freed] = ["cocoon"], [Poe2QuestObjects.Dreams[0].HoodedMentor] = ["hidden"],
        [Poe2QuestObjects.Dreams[1].Cocoon] = ["usable", "activated"], [Poe2QuestObjects.Dreams[1].Freed] = ["cocoon"], [Poe2QuestObjects.Dreams[1].HoodedMentor] = ["hidden"],
        [Poe2QuestObjects.Dreams[2].Cocoon] = ["usable", "activated"], [Poe2QuestObjects.Dreams[2].Freed] = ["cocoon"], [Poe2QuestObjects.Dreams[2].HoodedMentor] = ["hidden"],
        [Poe2QuestObjects.HoodedMentorCocoon] = ["show"],
        [Poe2QuestObjects.CedrusCross] = ["enabled"],
        [Poe2QuestObjects.WellOfPassing] = ["usable", "used"], [Poe2QuestObjects.EyeBarrier] = ["active"], [Poe2QuestObjects.MatikiEye] = ["wellcomplete"],
        [Poe2QuestObjects.NavaliBody] = ["active", Transition], [Poe2QuestObjects.NavaliEye] = ["summoned"],
        [Poe2QuestObjects.ElderCage] = ["interactable", "open"],
        // The wheel starts to turn and the nests on it die (on_state_active_1); a totem burns (on_transition).
        [Poe2QuestObjects.WaterWheel] = ["active"], [Poe2QuestObjects.WaterWheelNests] = ["active"], [Poe2QuestObjects.WaterWheelIcon] = ["secret_activated"],
        [Poe2QuestObjects.FreyaTotem] = [Transition],
        [Poe2QuestObjects.KinarhaShrine] = ["active"], [Poe2QuestObjects.KinarhaIcon] = ["secret_activated"],
        // Their on_interaction_started ends their use; created again, the heart would come a second time.
        [Poe2QuestObjects.HeartPlace] = [Transition], [Poe2QuestObjects.HeartDestroy] = [Transition],
        [Poe2QuestObjects.ElderWarrens] = ["freedom"], [Poe2QuestObjects.ElderCaverns] = ["freedom"], [Poe2QuestObjects.ElderShrike] = ["freedom"],
        [Poe2QuestObjects.CedrusHarbour] = ["freed"],
        // Not walk and hide: created again with them, they are gone.
        [Poe2QuestObjects.CedrusTownIntro] = ["hug", "sin_descend"],
        [Poe2QuestObjects.ElwynianTownIntro] = ["hug", "sin_descend"],
        [Poe2QuestObjects.HoodedMentorTownIntro] = ["descend"],
        // His create_state_introseen_1 would end the fade his WakeUp plays.
        [Poe2QuestObjects.DoryaniAtBeach] = ["introseen"],
        [Poe2QuestObjects.CeremonyCast[0]] = ["choosing_sequence"], [Poe2QuestObjects.CeremonyCast[1]] = ["choosing_sequence"],
        [Poe2QuestObjects.CeremonyCast[2]] = ["choosing_sequence"], [Poe2QuestObjects.CeremonyCast[3]] = ["choosing_sequence"],
        [Poe2QuestObjects.CeremonyCast[4]] = ["choosing_sequence"], [Poe2QuestObjects.CeremonyCast[5]] = ["choosing_sequence"],
        [Poe2QuestObjects.CeremonyCast[6]] = ["choosing_sequence"],
        // The horn blown: on_state_activated_1 fades the sandstorm out and turns the caravan's team to its calm idle.
        [Poe2QuestObjects.ClearSandstorm] = ["activated"],
        // The Soul Core placed (on_transition), the lever pulled (on_state_water_level_1 / _2).
        [Poe2QuestObjects.WaterwaysAltar] = [Transition],
        [Poe2QuestObjects.WaterwaysLever] = ["water_level"],
        // The key placed in the temple's door; Alva by the time portal turns to it (elevator_rising) and opens it.
        [Poe2QuestObjects.SunkenDoor] = [Transition],
        [Poe2QuestObjects.SeaGate] = [Transition],
        [Poe2QuestObjects.GatesGate1] = [Transition, "open"], [Poe2QuestObjects.GatesGate2] = [Transition, "open"],
        [Poe2QuestObjects.GatesSwitch] = ["activated"], [Poe2QuestObjects.GatesSwitch2] = ["activated"],
        [Poe2QuestObjects.MachinariumPedestal] = ["activate"],
        // His on_state_spawned_4 waits 3 s and flies away by the leaveN of the talk.
        [Poe2QuestObjects.PieceMentors[0].Npc] = PieceMentorStates, [Poe2QuestObjects.PieceMentors[1].Npc] = PieceMentorStates,
        [Poe2QuestObjects.PieceMentors[2].Npc] = PieceMentorStates, [Poe2QuestObjects.PieceMentors[3].Npc] = PieceMentorStates,
        // He appears and speaks (on_state_exists_1); the weapon forged, he can be asked (targetable).
        [Poe2QuestObjects.HoodedMentorDigsite] = ["exists", "targetable"],
        [Poe2QuestObjects.AlvaNearTimePortal] = ["elevator_rising", "portal_opening"],
        // Hidden at the summon already (on_state_activated_1); visible 0, by the flag the click sets, has a create event only.
        [Poe2QuestObjects.SummonServiWaterways] = ["visible"],
        [Poe2QuestObjects.SummonAlvaMachinarium] = ["visible"],
        [Poe2QuestObjects.SummonTujenJourneysEnd] = ["visible"],
    };

    static string[] PieceMentorStates => ["spawned", "leave1", "leave2", "leave3"];

    /// <summary>Whether an NPCTalk script sends its NPC's change in place: <c>DirtyStateMachine()</c> or
    /// <c>DirtyTransition()</c> on the NPC itself (no object prefix). The real server's own names for "send this
    /// component again": Una's "The Lost Lute" hand-in (NPCTalk 16, DirtyTransition: on_transition plays her
    /// idle_relaxed_01 with the lute), UnaHoodedOneInjured's "Use Ring" (DirtyStateMachine: on_state_convulse_1, her and
    /// the Hooded One's convulse_01), the Grim Tangle Una's song (DirtyStateMachine: on_state_sing_1, sing_01 and the
    /// interlude), Leitis' return to Clearfell (DirtyTransition: on_transition, portal_enter_02). Created again instead,
    /// each would only run its create_* events (no song, no convulsion, no portal). A call on another object
    /// (<c>globals.craftingbench.DirtyTransition()</c>, <c>ForEachOfType( … DirtyStateMachine(); )</c>) is not the
    /// NPC's.</summary>
    public static bool DirtyScript(string? script) =>
        Regex.IsMatch(Regex.Replace(script ?? "", @"ForEachOfType\((?:[^()]|\((?:[^()]|\([^()]*\))*\))*\)", ""),
            @"(?<![\w.])(?:this\.)?Dirty(?:StateMachine|Transition)\(\s*\)");

    /// <summary>The "seen" flag of an Act 1 boss, by its kill flag: set when the fight starts (QuestStates: "Kill the
    /// Devourer" needs MudBurrowerQuestSeenMudBurrower, "Destroy Praetor Draven" BitterGuyHusbandSeen ...). The real
    /// server sets them from the arenas' triggers, which the server does not have.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> SeenFlags = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["MillerDefeated"] = ["MillerSeen"],
        ["MudBurrowerQuestDefeatedMudBurrower"] = ["MudBurrowerQuestSeenMudBurrower"],
        ["TreeOfSoulsRedValeBossSlain"] = ["TreeOfSoulsRedValeBossActive"],
        // Lachlann's option 7 (NPCTalk 259) sets it with DoAction( Transform ): he is the boss from then on, so it is set
        // whenever the fight is on. QuestStates 70 "End Lachlann's Suffering"; MapPins 45 G1_7_Lachlann. His walk to his
        // family and that talk are not served (nothing says who sets BitterGuyReadyToTransform).
        ["BitterGuyDestroyed"] = ["BitterGuyTransformationConversationHad"],
        ["BitterGuyHusbandDefeated"] = ["BitterGuyHusbandSeen"],
        ["BitterGuyWifeDefeated"] = ["BitterGuyWifeSeen"],
        ["CanopyQuestBossDefeated"] = ["CanopyQuestBossAltarSeen"],
        ["ExecutionerSlain"] = ["ExecutionerSeen"],
        ["IronCountKilled"] = ["IronCountSeen", "IronCountArenaEntered"],
    };

    /// <summary>The waypoint a boss's death opens, by his kill flag (InstanceSessionPoe2.KillWaypoints).</summary>
    public static readonly IReadOnlyDictionary<string, string> KillWaypoints = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["BitterGuyDestroyed"] = "G1_11",
        ["ExecutionerSlain"] = "G1_14",
    };

    /// <summary>The flag a quest item sets when it falls to the ground, by its BaseItemTypes Id. No table names the setter;
    /// QuestStates do say when: 48 "Pick up Count Lachlann's Ring" (RingOfTheCountDropped, before 47's
    /// RingOfTheCountHeld), and 36 "Loot the Runes of Power" / 28–34 "Collect ... Runes of Power", which need
    /// TreeOfSoulsRedValeRunesSeen from before the first pickup on (33: with RunesPickedUp1), and 177 "Pick up the Essence of
    /// Water" (WaterGoddessEssenceDropped).</summary>
    public static readonly IReadOnlyDictionary<string, string> DroppedFlags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Metadata/Items/QuestItems/Gallows/Act1/RingOfTheCount"] = "RingOfTheCountDropped",
        [Poe2QuestObjects.Runes[0]] = RunesSeen,
        [Poe2QuestObjects.Runes[1]] = RunesSeen,
        [Poe2QuestObjects.Runes[2]] = RunesSeen,
        [Poe2QuestObjects.EssenceOfWater] = "WaterGoddessEssenceDropped",
    };

    /// <summary>Ends the Riverbank's hint "Talk to the wounded man". The client shows it in G1_1 for as long as the Player's
    /// quest flags lack this one (build 27491293: start 0x1410fa9e0, end 0x1410faf70, flag HASH32 0x8b0aa058) and never
    /// reports it done itself, so the server sets it. No file names the moment; in CharacterStartQuestState it stands in
    /// the same 33 of 98 rows as SamuelZombieAttackSeen, the flag of his talk, and in no other.</summary>
    public const string FirstNpcTutorial = "CompletedFirstNPCTutorial";

    /// <summary>The journal counts the runes: from the first obelisk's click on, in the vale.</summary>
    public const string RunesSeen = "TreeOfSoulsRedValeRunesSeen";
    static readonly string[] RunesHeld = ["TreeOfSoulsRedValeRunesPickedUp1", "TreeOfSoulsRedValeRunesPickedUp2", "TreeOfSoulsRedValeRunesPickedUp3"];

    /// <summary>The counting flags of <see cref="Implied"/> that hold no longer, one of the Runed Artifacts having been left on the
    /// ground: Una asks for more runes again, as the journal does (QuestStates 25-28 go by the three held flags). None once they
    /// are forged: the hand-in takes the held flags. Ours: no file says that the official server takes these flags back.</summary>
    public static IReadOnlyList<string> Outdated(IReadOnlySet<string> flags)
    {
        int held = RunesHeld.Count(flags.Contains);
        if (held == RunesHeld.Length || flags.Contains("TreeOfSoulsRedValeRunesForged")) return [];
        string[] counts = held == 0 ? ["TreeOfSoulsRedValeRunesPickedUp", "TreeOfSoulsRedValeAllRunesPickedUp"] : ["TreeOfSoulsRedValeAllRunesPickedUp"];
        return [.. counts.Where(flags.Contains)];
    }

    /// <summary>"Destroy the monsters guarding the Rune of Power." and "Destroy the Rust King ..." (QuestStates 27 and 26), each together with
    /// <see cref="RunesSeen"/>: on during that fight.</summary>
    public const string ObeliskFightActive = "TreeOfSoulsRedValeFightActive", RustKingActive = "TreeOfSoulsRedValeBossActive";

    /// <summary>What entering an area does to the Red Vale's flags: no fight goes on, and <see cref="RunesSeen"/> is on in the vale only, from the first
    /// artifact picked up. Recorded (27 Dec 2026): with two of them back in Clearfell the journal read "Investigate the Obelisks of Rust" (needs the flag
    /// off) and in the vale again "Collect Runes of Power" (needs it on).</summary>
    public static (IReadOnlyList<string> On, IReadOnlyList<string> Off) RedValeEntered(IReadOnlySet<string> flags, string area)
    {
        bool seen = area == "G1_5" && RunesHeld.Any(flags.Contains);
        string[] off = seen ? [ObeliskFightActive, RustKingActive] : [ObeliskFightActive, RustKingActive, RunesSeen];
        return (seen && !flags.Contains(RunesSeen) ? [RunesSeen] : [], [.. off.Where(flags.Contains)]);
    }

    /// <summary>The flags that follow from the ones a character has: with one Runed Artifact picked up
    /// TreeOfSoulsRedValeRunesPickedUp (Una's "Gather more Runes", NPCTalk 144/154: UnaTreePlayerHasSomeRunes), with all
    /// three TreeOfSoulsRedValeAllRunesPickedUp (her "Forge the Runes", 145/155: UnaTreePlayerHasAllRunes, in place of
    /// "Gather the Runes"); after the wounded man's talk <see cref="FirstNpcTutorial"/>; with the door to the Temple of Kopec open
    /// the way behind it, with Torvian met AratasAmbushComplete, on an island of Act 4 MakoruHaveSetSail. Only the missing ones.</summary>
    public static IReadOnlyList<string> Implied(IReadOnlySet<string> flags)
    {
        int held = RunesHeld.Count(flags.Contains);
        string[] follow = held == 0 ? [] : held < RunesHeld.Length ? ["TreeOfSoulsRedValeRunesPickedUp"]
            : ["TreeOfSoulsRedValeRunesPickedUp", "TreeOfSoulsRedValeAllRunesPickedUp"];
        // Act 6's three sleepers, counted: A6NightmareNPCsRescued1 to 3, and with all three "Return to the Hooded One"
        // (QuestStates 1590, his option 1).
        int rescued = Poe2QuestObjects.Dreams.Count(d => flags.Contains(d.RescuedFlag));
        for (int n = 1; n <= rescued; n++) follow = [.. follow, $"A6NightmareNPCsRescued{n}"];
        if (rescued == Poe2QuestObjects.Dreams.Length) follow = [.. follow, "A6NightmareNPCsRescued"];
        if (flags.Contains("SamuelZombieAttackSeen")) follow = [.. follow, FirstNpcTutorial];
        // Una leaves the Tree of Souls for good when the Hooded One is released, and only this flag ends her blocking there (Positioned
        // unblock_quest_flag). No client file sets it. Ours.
        if (flags.Contains("TreeOfSoulsMentorReleased")) follow = [.. follow, "UnaWalkUnblock"];
        // Risu's talk in the caravan comes after the one at his cage. A save from before 2026-12-29 may have it without: his cage could not be
        // finished any more. Ours.
        if (Poe2QuestObjects.RisuFreedFirst && (flags.Contains("DefectorQuestGiveSeen") || flags.Contains("RisuRevealedTraitorsPassage")))
            follow = [.. follow, Poe2QuestObjects.RisuFreed];
        // Ancient Vows (208/210) starts on picking up either relic, even before visiting the altar.
        if (flags.Contains("MedallionSerpentClanHeld") || flags.Contains("MedallionHyenaClanHeld"))
            follow = [.. follow, "OneMedallionHeld"];
        // The busts of the High Templar's Estate, found or already on their plinths.
        int busts = Enumerable.Range(1, 4).Count(n => flags.Contains($"DominusBustHeldBefore{n}"));
        for (int n = 1; n <= busts; n++) follow = [.. follow, $"DominusBustsHeldOrPlacedTotal{n}"];
        // The way down behind the Temple of Kopec's door is hidden without the second flag (LowerDoorTransition.ot), which no
        // client file sets; QuestStates 252 "You have used the key to open the entrance ... Enter it" needs the first: with it. Ours.
        if (flags.Contains("G3_12EntranceOpened")) follow = [.. follow, "ZigguratEntranceUnlocked"];
        // Utopia (416) uses the encounter flag, not the introduction written by ClericArastas #0.
        // Leave the third-piece cutoff to the journal, including on returning characters.
        if (flags.Contains("ClericIntroductionSeen")) follow = [.. follow, "ArastasClericSeen"];
        // Torvian stands behind the church of Arastas, whose fight (QuestStates 344 "Survive the ambush.", a script of the server's
        // that is not served) comes before his (342): the ambush is over for who has met him. Rhodri appears with it. Ours.
        if (flags.Contains("ArastasGuardBossSeen")) follow = [.. follow, "AratasAmbushComplete"];
        // QuestStates 373 "Pick an island and set sail." goes over to 372 "Explore the Islands": with the first island reached. Ours.
        if (flags.Contains("MakoruSetSail") && flags.Any(f => f.StartsWith("Visited-G4_", StringComparison.Ordinal) && f != "Visited-G4_Town"))
            follow = [.. follow, "MakoruHaveSetSail"];
        follow = [.. follow, .. Poe2QuestObjects.PieceFlags(flags)];
        // QuestStates 347 "Follow the Preacher": once he has greeted the player. Ours.
        if (flags.Contains("TwilightOrderIslandWelcomeSeen")) follow = [.. follow, "TwilightOrderOnTheSpearSeen"];
        // QuestStates 655 "Pick up the Gemcrust Skull": the fight is over with the Heart and the Revulsion dead.
        if (flags.Contains("Act5BlightedCoreKilled") && flags.Contains("Act5BlightedBossKilled"))
            follow = [.. follow, "Act5BlightedCoreFightCompleteJustNow", "Act5BlightedCoreFightComplete"];
        // Dear Veronica (628) requires a return and a used book. Pleasure and Pain (641) ends with
        // Armando's own book. The tracker and the actual encounter use different kill flags.
        if (flags.Contains("Act5GladiatorArenaBossKilled") && flags.Contains("CyclopsBossDropGiven") &&
            flags.Contains("Act5GladiatorArenaRewardTaken") && flags.Contains("CyclopsBossSkillBookUsed"))
            follow = [.. follow, "Act5GladiatorArenaQuestComplete"];
        bool den = flags.Contains("Act5DenOfPleasureBossKilled") || flags.Contains("Act5DenOfPleasureBossKilledJustNow");
        if (den)
        {
            follow = [.. follow, "Act5DenOfPleasureBossKilled"];
            if (flags.Contains("DwarvenPipeBossSkillBookUsed")) follow = [.. follow, "Act5DenOfPleasureQuestComplete"];
        }
        // Rafe's leads (1898-1914). His map topics are optional after finding the corresponding places.
        // Keep actual objectives separate from topics. Nothing in his conversation opens the chest.
        if (flags.Contains("A5PrisonerIntroductionSeen") || flags.Contains("A5PrisonerIntroduction2Seen"))
            follow = [.. follow, "Act5UndercroftRafeSeen"];
        if (flags.Contains("A5PrisonerIntroduction2Seen"))
        {
            bool crypt = flags.Contains("Act5BlightedCoreFightComplete") ||
                flags.Contains("Act5BlightedCoreKilled") && flags.Contains("Act5BlightedBossKilled");
            bool treasure = flags.Contains("Act5PrisonerSuppliesQuestComplete");
            if (crypt || flags.Contains("A5PrisonerBlightedCryptQuestMapSeen") || flags.Contains("A5PrisonerBlightedCryptQuestCompleteSeen"))
                follow = [.. follow, "Act5UndercroftRafeCryptTopicDone"];
            if (den || flags.Contains("A5PrisonerDenOfPleasureQuestMapSeen") || flags.Contains("A5PrisonerDenOfPleasureQuestCompleteSeen"))
                follow = [.. follow, "Act5UndercroftRafeDenTopicDone"];
            if (treasure || flags.Contains("Act5PrisonerSuppliesQuestMapSeen"))
                follow = [.. follow, "Act5UndercroftRafeTreasureTopicDone"];
            if (crypt) follow = [.. follow, "Act5UndercroftRafeCryptQuestDone"];
            if (crypt && den && treasure) follow = [.. follow, "Act5UndercroftRafeQuestComplete"];
        }
        // QuestStates 268 "The Large Soul Core near Alva is now retrievable": with both generators on (269 "activate two Generators").
        if (Poe2QuestMarkers.Generators.All(flags.Contains)) follow = [.. follow, "MachinariumAll3GeneratorsActive"];
        // The flags of WorldAreas that raise the level of an act's other areas, where the boss's own have another name. The two
        // bosses of the Bone Pits have one flag together: with both dead (inferred from its plural).
        if (flags.Contains("Act4CaptainHartlinKilledJustNow")) follow = [.. follow, "Act4CaptainHartlinKilled"];
        if (flags.Contains("MastodonTusksBossKilled") && flags.Contains("BonePitsNecromancerBossKilled")) follow = [.. follow, "MastodonBossesKilled"];
        // The map pins of the bells, done with the last of them.
        if (flags.Contains("TwilightExaltedBellUsed") && flags.Contains("TwilightRegalBellUsed")) follow = [.. follow, "G4_8b_BellsFound"];
        if (new[] { "Alchemy", "Chance", "Regal" }.All(b => flags.Contains($"Act5NobleTerraces{b}BellUsed"))) follow = [.. follow, "Act5NobleTerracesBellsComplete"];
        return [.. follow.Where(f => !flags.Contains(f))];
    }

    /// <summary>The seen flags of a boss with these kill flags.</summary>
    public static IEnumerable<string> SeenFor(IEnumerable<string> killFlags) =>
        killFlags.SelectMany(k => SeenFlags.GetValueOrDefault(k) ?? []).Distinct();

    /// <summary>The areas an NPCTalk script's <c>EnableWaypoint(G2_1)</c> calls activate (the Hooded One's end of
    /// Act 1).</summary>
    public static IReadOnlyList<string> EnabledWaypoints(string? script) =>
        [.. Regex.Matches(script ?? "", @"EnableWaypoint\(\s*([\w\-]+)\s*\)").Select(m => m.Groups[1].Value)];

    /// <summary>The area of the script's <c>AreaTransitionTo(G2_1, false, 0.1)</c>, or null.</summary>
    public static string? AreaTransition(string? script) =>
        Regex.Match(script ?? "", @"AreaTransitionTo\(\s*([\w\-]+)") is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>The telepad of the script's <c>MovePlayerToTelepad( 10 )</c> and the seconds of the Delay it stands in, or
    /// null.</summary>
    public static (int Telepad, double Seconds)? MoveToTelepad(string? script) =>
        Regex.Match(script ?? "", @"(?:Delay\(\s*(\d+(?:\.\d+)?)\s*,[^;]*?)?MovePlayerToTelepad\(\s*(\d+)\s*\)") is { Success: true } m
            ? (int.Parse(m.Groups[2].Value), m.Groups[1].Success ? double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0) : null;

    /// <summary>The event of the script's <c>DispatchRulesetEvent(returntoboat)</c>, or null.</summary>
    public static string? RulesetEvent(string? script) =>
        Regex.Match(script ?? "", @"DispatchRulesetEvent\(\s*(\w+)\s*\)") is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>Whether the script uses the exit to the endgame hub: <c>globals.endgame_transition.TriggerInteraction(
    /// triggerer )</c>, Doryani's "Travel to Utzaal" in the Nexus of Nightmare. The script names no area; besides the way
    /// back, the Nexus connects only to The Ziggurat Refuge.</summary>
    public static bool UsesEndgameTransition(string? script) =>
        Regex.IsMatch(script ?? "", @"\bglobals\.endgame_transition\.TriggerInteraction\(");

    /// <summary>The NPC type name the script's <c>ForceInteractWithNPC( globals.una_injured )</c> names (the client's
    /// globals: una_injured → UnaHoodedOneInjured, hooded_one_injured → HoodedMentorInjured), or the type path in its
    /// place (Act 5's town), or null.</summary>
    public static string? ForcedNpc(string? script) =>
        Regex.Match(script ?? "", @"ForceInteractWithNPC\(\s*'[^']*/(\w+)'\s*\)") is { Success: true } path ? path.Groups[1].Value
            : ForcedGlobal(script) is { } global ? ForcedNpcTypes.GetValueOrDefault(global) : null;

    /// <summary>The client global the script's <c>ForceInteractWithNPC( globals.una_injured )</c> names, or null.</summary>
    public static string? ForcedGlobal(string? script) =>
        Regex.Match(script ?? "", @"ForceInteractWithNPC\(\s*globals\.(\w+)\s*\)") is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>The client's NPC globals the Act 1 scripts force a dialogue with, by the type name that sets them.</summary>
    public static readonly IReadOnlyDictionary<string, string> ForcedNpcTypes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["una_injured"] = "UnaHoodedOneInjured",
        ["hooded_one_injured"] = "HoodedMentorInjured",
    };

    /// <summary>The NPC type name whose dialogue the script opens again by itself, and after how many seconds
    /// (<c>Delay( 4.0, { globals.hooded_one_reveal.TriggerInteraction(triggerer); … } )</c>), or null.</summary>
    public static (string Npc, double Seconds)? TriggeredInteraction(string? script)
    {
        var m = Regex.Match(script ?? "", @"(?:Delay\(\s*([\d.]+)\s*,\s*\{\s*)?globals\.(\w+)\.TriggerInteraction\(");
        if (!m.Success || !TriggeredNpcTypes.TryGetValue(m.Groups[2].Value, out var npc)) return null;
        return (npc, m.Groups[1].Success ? double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0);
    }

    /// <summary>The NPC globals the scripts trigger, by the type name behind them. Not here: endgame_transition (Doryani's "Travel
    /// to Utzaal"), which is no NPC (<see cref="Poe2ScriptedWays.TakesEndgameWay"/>).</summary>
    static readonly IReadOnlyDictionary<string, string> TriggeredNpcTypes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["hooded_one_reveal"] = "HoodedMentorReveal",
    };
}
