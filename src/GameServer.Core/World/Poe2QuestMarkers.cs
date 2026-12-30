namespace GameServer.Core.World;

/// <summary>
/// The campaign's "seen" / "nearby" / "entrance" quest steps that no client file sets (Agents/docs/poe2-quests-act1-2.md,
/// poe2-quests-act3-4.md, 2026-12-05). The rooms place a server-only marker for each one (BaseEvents server_only, mostly
/// no_serialise, no data of their own: <c>1_7/Objects/TombProximityTrigger.ot</c>, <c>4_1_1/Objects/VolcanicWarrensEntranceQuestFlag.ot</c>
/// …); the real server's script on the marker sets the flag when a player comes near. The server does that here: each
/// marker the level places becomes a <see cref="Poe2QuestObjects.Trigger"/> at its cell, run by the session's trigger
/// tick (InstanceSessionPoe2.QuestObjects.cs), on unless <c>Game_POE2_QUEST_MARKERS=0</c>.
/// <para><b>Which flag.</b> No client file links a marker to its flag (the server part of an .ot is not shipped). Each row
/// pairs them by the client's own names and texts, and the row says which: the marker's name is the flag's
/// (<c>SkullmawStairwayEntranceQuestFlag</c> is QuestFlags row and marker alike), or the marker "<c>XEntranceQuestFlag</c>"
/// / "<c>XProximityTrigger</c>" of the area whose QuestStates step needing "<c>XEntranceSeen</c>" / "<c>…XNearby</c>"
/// reads "Enter X." / "Search X". The walkthroughs on poe2wiki.net (web:poe2wiki.net, data/web/poe2wiki, quests_web.py)
/// describe each of these steps as reached by walking up to the place, never by a click or a dialogue.</para>
/// <para><b>Which radius.</b> The marker's own client ProximityTrigger where it has one (Volcanic Warrens: 80), else a
/// client ProximityTrigger the game puts at the same thing (the Hooded One in the Tree of Souls: 50, the trigger that
/// shows the tree's title card). Every other marker has no radius in the files: those use
/// <see cref="TitleCardRadius"/>, ours (see there).</para>
/// </summary>
public static class Poe2QuestMarkers
{
    /// <summary>Whether the markers set their flags (env <c>Game_POE2_QUEST_MARKERS=0</c> turns them off).</summary>
    public static bool Enabled => Environment.GetEnvironmentVariable("Game_POE2_QUEST_MARKERS") != "0";

    /// <summary>Ours, for a marker without a radius in the files: 50 cells, the radius 26 of the 63 client
    /// ProximityTriggers that show an area's title card (ShowTitleCard) in the Act 1–4 and interlude areas have (the next,
    /// 70, has 14; scripts/re/poe2 radii listing, 2026-12-05). The title card is the client's own "you have found X", which
    /// is what these steps say. Not the real server's value, which no file holds.</summary>
    public const int TitleCardRadius = 50;

    /// <summary>A marker: the placed object type, the radius (cells), the flags it sets, the flags it needs and the flags
    /// that stop it, and the evidence for the pairing (<see cref="Poe2QuestMarkers"/>).</summary>
    public sealed record Marker(string Type, int Radius, string[] Sets, string[] Requires, string[] Excludes, string Evidence,
        (string Flag, double Seconds)? Later = null, string? Room = null);

    const string A1 = "Metadata/Terrain/Gallows/Act1/", A2 = "Metadata/Terrain/Gallows/Act2/", A3 = "Metadata/Terrain/Gallows/Act3/",
        A4 = "Metadata/Terrain/Gallows/Act4/", P1 = "Metadata/Terrain/Gallows/Act4_Interlude/Part1/",
        P2 = "Metadata/Terrain/Gallows/Act4_Interlude/Part2/", P3 = "Metadata/Terrain/Gallows/Act4_Interlude/Part3/", A5 = "Metadata/Terrain/Gallows/Act5/", A6 = "Metadata/Terrain/Gallows/Act6/";

    /// <summary>A marker of a type that other areas have too: only in rooms whose path has <paramref name="room"/>.</summary>
    static Marker SeenIn(string room, string type, string flag, string evidence) => Seen(type, flag, evidence) with { Room = room };

    static Marker Seen(string type, string flag, string evidence, int radius = TitleCardRadius, string[]? requires = null) =>
        new(type, radius, [flag], requires ?? [], [flag], evidence);

    const string Seal = "the seal's own title marker; QuestStates 172 'Find and activate additional Ancient Seals'; coming to it is our choice";

    /// <summary>VaalPowerGem.ot's interaction_distance_override (Jiquani's Sanctum), cells.</summary>
    const int CoreReach = 20;

    /// <summary>The flags of the Sanctum's two generators, in the order the level places their markers. What turns one on (a medium Soul
    /// Core, no item either) is not served: coming to it is our choice.</summary>
    public static readonly string[] Generators = ["MachinariumLowerPowerFirstGenerator", "MachinariumLowerPowerSecondGenerator"];

    /// <summary>Every marker of build 26744644 paired with a flag (the evidence per row).</summary>
    public static readonly IReadOnlyList<Marker> All =
    [
        // ---- Act 1 ----
        Seen(A1 + "1_4/Objects/GrimTangleSeen", "GrimTangleEntranceSeen",
            "the Grelwood's marker at the Grim Tangle's entrance; QuestStates 53 'Una … has instructed you to travel through the Grim Tangle in the Grelwood'"),
        // The Hooded One in the Tree of Souls: his own client ProximityTrigger (radius 50, disable_quest_flag
        // TreeOfSoulsMentorReleased) shows the tree's title card; QuestStates 42 "You have found the Tree of Souls".
        new("Metadata/NPC/Four_Act1/HoodedMentorOldForestInTree", 50, ["TreeOfSoulsTreeSeen"], [],
            ["TreeOfSoulsTreeSeen", "TreeOfSoulsMentorReleased"],
            "client: HoodedMentorOldForestInTree.ot ProximityTrigger radius 50 (title card TitleCardTreeOfSouls); QuestStates 42"),
        // The roots (the four blockers, Poe2QuestBlocking): QuestStates 55 "You have found roots blocking the path".
        new(Poe2QuestBlocking.GrimTangleRoots, TitleCardRadius, ["GrimTangleRootsSeen"], [],
            ["GrimTangleRootsSeen", "GrimTangleRootsUnblocked"],
            "the roots' own blockers (no marker of their own); QuestStates 51/55; web:poe2wiki.net 'The Mysterious Shade'"),
        Seen(A1 + "1_7/Objects/TombProximityTrigger", "BitterGuyTombNearby",
            "Cemetery marker by the Tomb of the Consort's entrance; QuestStates 75/90 'Search the Tomb of the Consort'; radius: her distance when the flag came, official server, 28 Dec, 1.0.1, seen once (54.5)", radius: 55),
        Seen(A1 + "1_7/Objects/MausoleumProximityTrigger", "BitterGuyMausoleumNearby",
            "Cemetery marker by the Mausoleum's entrance; QuestStates 80/85 'Search the Mausoleum'; radius: as the Tomb's, seen once (63.6)", radius: 64),
        Seen(A1 + "1_15/Objects/CountFirstSighting", "ManorSeenCountBelow",
            "Ogham Manor's first sighting marker (hole_upper.arm); QuestStates 111 'You have spotted the Mad Wolf. Find your way into the pit below'; Count Geonor's client Function first_encounter is that scene"),
        // ---- Act 2 ----
        Seen(A2 + "2_3a/Objects/LockedGateProximityTrigger", "LockedGateSeen",
            "the Halani Gates' marker; QuestStates 159 'The Halani Gates are unexpectedly closed'"),
        Seen(A2 + "2_10_1/Objects/QuarryCrane_ExitPortal", "A2FoundryEntranceSeen", "QuestStates 157 'Enter Mawdun Mine.'; coming near the crane is our choice"),
        Seen(A2 + "2_3/Objects/SandstormProximityTrigger", "DesertSandstormSeen",
            "the Halani Gates' sandstorm marker (beside SandstormTitle's client title card, disable_quest_flag SandstormHornUsed); QuestStates 141 'You have found a desert sandstorm that is blocking the path forward'"),
        Seen(Poe2QuestObjects.GatesSwitch2, Poe2QuestObjects.SecondGateOpened,
            "the second gate's mechanism, which has no interaction; QuestStates 145; that it opens when the player comes near is our choice", requires: [Poe2QuestObjects.FirstGateOpened]),
        Seen("Metadata/QuestObjects/Four_Act2/G2_3_Gate3Trigger", "G2_3ThirdGateBrokenSeen",
            "marker name (a named point of boss_endcap.arm, its .ot server_only); QuestStates 144 'The third Gate mechanism has been destroyed. Fight your way forward'", requires: [Poe2QuestObjects.SecondGateOpened]),
        Seen(A2 + "2_6/Objects/AncientSeal1Title", "TitanValleySealActivated", Seal), Seen(A2 + "2_6/Objects/AncientSeal2Title", "TitanValleySealActivated", Seal),
        Seen(A2 + "2_6/Objects/AncientSeal3Title", "TitanValleySealActivated", Seal),
        Seen("Metadata/QuestObjects/Four_Act2/TitanValleyQuestController", "TitanGrottoEntranceOpen",
            "the quest's marker by the way into the grotto; QuestStates 171 'You have opened the way into the Titan Grotto. Enter it.'; that one seal is enough is our choice", requires: ["TitanValleySealActivated"]),
        Seen(A2 + "2_town/Objects/CaravanBlocker", "EndOfA2GoingWrongWay",
            "the marker between the shrine and the caravan; QuestStates 124, the text of 125 for who goes the wrong way", requires: ["A2PerennialKingSlain"]),
        Seen(A2 + "2_5/Objects/LightlessPassageEntranceQuestFlag", "LightlessPassageEntranceSeen",
            "Mastodon Badlands marker; QuestStates 892 'Enter Lightless Passage.'"),
        Seen("Metadata/Terrain/Gallows/Leagues/Abyss/AbyssHub/Objects/WellOfSoulsEntranceQuestFlag", "WellOfSoulsEntranceSeen",
            "Lightless Passage marker; QuestStates 890 'Enter the Well of Souls.'"),
        // ---- Act 3 ----
        Seen("Metadata/QuestObjects/Four_Act3/TownWaterSeen", "G3_Town_Water_Seen",
            "Ziggurat Encampment marker; QuestStates 288 'The Sunken City of Utzaal appears to live up to its name'"),
        Seen(A3 + "3_8/Objects/AggoratProximityTrigger", "AggoratEntranceSeen",
            "The Drowned City's marker; QuestStates 258 'You have found the entrance to Aggorat'"),
        // The town's side of the lift: he who rode it stands 29 cells from the portal.
        new(A3 + "3_12/Objects/TimePortal", TitleCardRadius, ["Act3TownAlvaPortalRising"], ["MakeTimePortalVisible"], ["TimePortalSeen"],
            "AlvaZigguratEncampmentNearTimePortal.ot: elevator_rising follows the first flag, portal_opening the second; QuestStates 246 "
            + "'Enter the Time Portal' needs the second. Between them her elevator_g3_town_01 (18500 ms, rig.amd): our choice",
            Later: ("TimePortalSeen", 18.5)),
        Seen(A3 + "3_14/Objects/AggoratProximityTrigger", "AggoratEntranceSeenPast",
            "Utzaal's (the past) marker; QuestStates 240 'You have found Aggorat. Enter it and seek out the Black Chambers'"),
        Seen(Poe2QuestObjects.SummonAlvaWaterways, "G3_2_2EntranceSeenNoCrystal", "QuestStates 285 'You have discovered a stone altar ... Summon Alva'; coming near it is our choice"),
        Seen(Poe2QuestObjects.SummonAlvaMachinarium, "AlvaG3MachinariumSummonAllySeen", "QuestStates 277 'You have discovered another stone altar. Summon Alva'; coming near it is our choice"),
        Seen(Poe2QuestObjects.SummonAlvaSanctum, "AlvaG3_6_2SummonAlvaSeen", "QuestStates 271 'You've found a mysterious symbol on the floor. Summon Alva'; coming near it is our choice"),
        Seen(A3 + "3_6_1/Objects/VaalKeyGem", "SmallSoulCoreHeld", "marker name; QuestStates 274 'You have found a small Soul Core'. The "
            + "core is no item (QuestItems has none) and no object of it is known: coming to a place of one, within the interaction_distance_override of the Sanctum's VaalPowerGem, is our choice", CoreReach),
        Seen(A3 + "3_6_2/Objects/GeneratorSeen", "AlvaG3GeneratorsSeen",
            "Jiquani's Sanctum marker by the generators; QuestStates 268 '… use them to activate two Generators'"),
        Seen("Metadata/NPC/Four_Act3/DoryaniZigguratEndgameSequence", "DoryaniGoToZigguratPresentSeen",
            "QuestStates 235 'Survive the Cataclysm' follows 237 'Speak to Doryani in Ziggurat Encampment' (both in the past) and comes before his talk; coming to him is our choice",
            requires: ["DoryaniDefeated", "G3InThePast"]),
        // ---- Act 4 ----
        Seen("Metadata/NPC/Four_Act4/AlvaKingsmarchIntroOverBridge", "KingsmarchIntroFollowAlva",
            "QuestStates 376 'Speak to Alva about selling your artefacts' follows 377 'Meet up with Alva'; coming near her is our choice", requires: ["KingsmarchDoryaniTheSearchSeen"]),
        Seen(A4 + "4_8b/Objects/ChurchEncounterPriestTrigger", "TwilightOrderCommotionHeard",
            "the church encounter's marker outside; QuestStates 346 'Investigate the commotion outside the church'; coming near it is our choice", requires: ["TwilightOrderOnTheSpearSeen"]),
        Seen("Metadata/Monsters/TwilightOrder/TwilightOrderExcavationOverlord/Objects/ArenaMiddle", "ExcavationBossArenaEntered",
            "the middle of the arena; QuestStates 339 'Confront Kanu and the First Herald'"),
        Seen(A4 + "4_1_1/Objects/VolcanicWarrensEntranceQuestFlag", "VolcanicWarrensEntranceSeen",
            "client: the marker's own ProximityTrigger radius 80 (reveals the entrance on the minimap); QuestStates 410 'Enter the Volcanic Warrens.'", 80),
        Seen(Poe2QuestObjects.FreyaEncounter, "JourneysEndFreyaSeen", "QuestStates 464 'Summon Tujen.'; coming near her is our choice"),
        SeenIn("entrance_act4", A4 + "4_13/Objects/SubareaEntranceQuestFlag", "Act4PlundersPointExpeditionDungeonEntered",
            "its name and its room, the Deserted Post's entrance; QuestStates 472 'Explore the Deserted Post.'"),
        Seen(Poe2DesertedPost.Summon, "Act4ExpeditionDungeonFarrowSummonSeen", "QuestStates 471 'Summon Farrow.'; coming near the point is our choice"),
        Seen(A4 + "4_2_1/Objects/JourneysEndEntranceProximityTrigger", "JourneysEndEntranceSeen",
            "marker name; QuestStates 458 \"Enter Journey's End.\""),
        new(Poe2QuestObjects.HoodedMentorDigsite, TitleCardRadius, ["ExcavationHoodedMentorSeen"], ["ExcavationFirstHeraldDefeated"], ["ExcavationHoodedMentorWeaponForged"],
            "QuestStates 334 'Witness the Hooded One reforge the Weapon.', then 333 'Speak to The Hooded One.' with the second flag. His .ot speaks "
            + "from 3 s on, the last line 14200 ms later: the second flag then (our choice; no file times the forging)",
            Later: ("ExcavationHoodedMentorWeaponForged", 17.2)),
        Seen(A4 + "4_11_1b/Objects/HeartOfTheTribeEntranceQuestFlag", "HeartOfTheTribeEntranceSeen",
            "marker name; QuestStates 326 'Enter the Heart of the Tribe.'"),
        Seen("Metadata/NPC/Four_Act4/Navali", "EyeOfHinekoraNavaliSeen", "QuestStates 536 'Speak to Matiki.' after 'Meet up with Matiki.'; coming near Navali, beside him, is our choice"),
        SeenIn("/4_4_1/", "Metadata/MiscellaneousObjects/AreaTransition_Animate_LowDist", "HallsOfTheDeadEntranceSeen",
            "QuestStates 530 'Enter the Halls of the Dead.'; coming near its entrance is our choice"),
        Seen(A4 + "4_4_2/Objects/AncestorPortal", "HallsOfDeadEnterDeathRealm",
            "QuestStates 525 'Enter the portal to meet the Mother' after 526 'Explore further'; coming near the portal is our choice", requires: ["HallsOfDeadContinueForward"]),
        // ---- Interludes ----
        Seen(P1 + "P1_1/Objects/AltarToTheFirstOnesEntranceQuestFlag", "AltarToTheFirstOnesEntranceSeen",
            "marker name; QuestStates 551 'Enter the Stones of Serle.'"),
        Seen(P1 + "P1_1/Objects/BlackwoodEntranceQuestFlag", "BlackwoodEntranceSeen",
            "marker name; QuestStates 552 'Find a way through the Darkness.'"),
        Seen(P1 + "P1_3/Objects/HoltenEntranceQuestFlag", "HoltenEntranceSeen", "marker name; QuestStates 538 'Enter Holten.'"),
        Seen(P1 + "P1_4/Objects/HoltenEstateEntranceQuestFlag", "HoltenEstateEntranceSeen",
            "marker name; QuestStates 536 'Enter Holten Estate.'"),
        Seen(P2 + "P2_1/Objects/GalaiGatesEntranceQuestFlag", "GalaiGatesEntranceSeen",
            "marker name; QuestStates 574 'Enter the Galai Gates.'"),
        Seen(P2 + "P2_1/Objects/PoolsOfKhatalEntranceQuestFlag", "PoolsOfKhatalEntranceSeen",
            "marker name; QuestStates 581 'Enter the Pools of Khatal.'"),
        Seen(P2 + "P2_1/Objects/TowerEntranceQuestFlag", "P2_1TowerEntranceSeen",
            "marker name; QuestStates 586 'Ascend the tower of Ab Binayi.'"),
        Seen(P2 + "P2_1/Objects/SkullmawStairwayEntranceQuestflag", "SkullmawStairwayEntranceQuestFlag",
            "client: QuestFlags has a row of the marker's own name"),
        Seen(P2 + "P2_2/Objects/SelKhariSanctuaryEntranceQuestFlag", "SelKhariSanctuaryEntranceSeen",
            "marker name; QuestStates 579 'Enter the Sel Khari Sanctuary.'"),
        Seen(P3 + "P3_1/Objects/KriarVillageEntranceQuestFlag", "KriarVillageEntranceSeen",
            "marker name; QuestStates 608 'Enter Kriar Village.'"),
        Seen(P3 + "P3_3/Objects/HowlingCavesEntranceQuestFlag", "HowlingCavesEntranceSeen",
            "marker name; QuestStates 885 'Enter the Howling Caves.'"),
        // ---- Act 5 ----
        Seen(Poe2QuestObjects.HoodedMentorHarbour, "A5HoodedMentorOriathHarbourSeen", "QuestStates 614 'Speak to the Hooded One.'; coming near him is our choice"),
        Seen(A5 + "5_1/Objects/CedrusRescueTitle", "CedrusSeen", "client ProximityTrigger radius 60 (its title card); QuestStates 612 'Free the Stranded Man'", radius: 60),
        Seen(Poe2QuestObjects.CedrusTownIntro, Poe2QuestObjects.TownGreeting,
            "the conversation his client Function intro_dialogue plays; QuestStates 605 'Speak to Cedrus'; coming near him is our choice"),
        Seen(A5 + "5_1/Objects/RampartEncampmentEntranceQuestFlag", "RampartEncampmentEntranceSeen", "marker name; QuestStates 607"),
        Seen(A5 + "5_2/Objects/CisternExitAudioEvent", "SlumsCisternExitSeen", "marker name; QuestStates 601"),
        Seen(A5 + "5_3_1/Objects/PlazaOfPatronsEntranceQuestFlag", "PlazaOfPatronsEntranceSeen", "marker name; QuestStates 597"),
        Seen(A5 + "5_5/Objects/EternalPantheonEntranceQuestFlag", "EternalPantheonEntranceSeen", "marker name; QuestStates 595"),
        Seen(A5 + "5_5/Objects/GladiatorsArenaEntranceQuestFlag", "GladiatorArenaEntranceSeen", "marker name; QuestStates 637"),
        Seen(A5 + "5_10/Objects/DenOfPleasuresEntranceQuestFlag", "DenOfPleasureEntranceSeen", "marker name; QuestStates 647"),
        Seen(A5 + "5_8_1/Objects/GardensOfCeciliaEntranceQuestFlag", "GardensOfCeciliaEntranceSeen", "marker name; QuestStates 588"),
        Seen(A5 + "5_9/Objects/FallenEstatesEntranceQuestFlag", "FallenEstatesEntranceSeen", "marker name; QuestStates 586"),
        Seen(A5 + "5_10/Objects/EstateOfTheHighTemplarEntranceQuestFlag", "EstateOfTheHighTemplarEntranceSeen", "marker name; QuestStates 581"),
        Seen(A5 + "5_12/Objects/CradleOfTheNineEntranceQuestFlag", "CradleOfTheNineEntranceSeen", "marker name; QuestStates 570"),
        Seen(A5 + "5_14/Objects/NobleTerracesEntranceQuestFlag", "NobleTerracesEntranceSeen", "marker name; QuestStates 552"),
        Seen(Poe2QuestObjects.Plinth(2), "DominusEstatesFireplaceSeenWithBusts",
            "QuestStates 574 'Place the Busts on the Plinths.' after 575 'Meet Elwynian in the Dining Room.'; coming near the plinths is our choice",
            requires: ["DominusBustsHeldOrPlacedTotal4"]),
        Seen(A5 + "5_15/Objects/Beast_PanController", "LumeriusSpeechBegun",
            "client: its Function lumerius_speech plays the speech, its ProximityTrigger has radius 140; QuestStates 550 'Witness Lumerius' Speech.'", radius: 140),
        Seen(Poe2QuestObjects.SummonCedrusPlaza, "PlazaOfPatronsCedrusSummonSeen", "QuestStates 640 'Summon Cedrus.'; coming near it is our choice"),
        Seen(Poe2QuestObjects.SummonPantheon, "CedrusHoodedMentorSummonEternalPantheonSeen", "QuestStates 593 'Summon Cedrus and Hooded One'; coming near it is our choice"),
        Seen(Poe2QuestObjects.InnocenceTemple, "Act5PantheonSpeakToInnocence",
            "QuestStates 591 'Speak to Innocence.' after 592 'Follow Cedrus and Hooded One'; coming near him is our choice"),
        Seen(Poe2QuestObjects.RafeStash + "Controller", Poe2QuestObjects.NearRafeStash,
            "WaterfallLandmarkChest.chest_visible follows proximity. Local reveal in place of the waterfall switch."),
        Seen(A5 + "5_10/Objects/ElwynianDoorSequenceMarkerTemp", "ElwynianDoorSequenceSeen",
            "The marker before the exit. WorldAreas G5_11 grants the same flag on entry.", requires: ["FallenEstatesCedrusElwynianSummonSeen"]),
        Seen(Poe2QuestObjects.SummonCedrusEstates, "FallenEstatesCedrusElwynianSummonSeen", "QuestStates 584 'Summon Cedrus and Elwynian'; coming near it is our choice"),
        Seen(Poe2QuestObjects.SummonCedrusCradle, "CradleOfTheNineCedrusSummonSeen", "QuestStates 568 'Summon Cedrus.'; coming near it is our choice"),
        Seen(A5 + "5_13/Objects/CradleCutsceneController", "Act5CradleFoundCeremony",
            "marker name, at the opening the ceremony is seen through; the cast's choosing_sequence 1 and the arena's way (AreaTransition_Arena visible 1) follow this flag; QuestStates 565 'Witness the Choosing Ceremony.'. That coming near sets it is our choice")
            with { Later = ("Act5CradleWitnessCeremony", Poe2QuestObjects.CeremonySeconds) },
        Seen(A5 + "5_13/Objects/EssiePauliusArenaTitle", "CradleEssieSeen",
            "client: the arena's title card; QuestStates 563 'Speak to Essie, the Missing Child.' comes before the fight's flag. The arena's title as its place is our choice"),
        // ---- Act 6 ----
        Seen(A6 + "6_1/Objects/TavakaisDreamEntranceQuestFlag", "TavakaisDreamEntranceSeen", "marker name; QuestStates 1593"),
        Seen(A6 + "6_1/Objects/RedRealmsEntranceQuestFlag", "RedRealmEntranceSeen", "marker name; QuestStates 1592"),
        Seen(A6 + "6_1/Objects/AsalasDreamEntranceQuestFlag", "AsalasDreamEntranceSeen", "marker name; QuestStates 1591"),
        Seen(Poe2QuestObjects.HoodedMentorExpanse, "Act6HoodedMentorSummonedPathOfExile",
            "client: his spawned 2 follows this flag; QuestStates 1597 'Speak to the Hooded One.'; coming near him is our choice"),
        Seen(Poe2QuestObjects.HoodedMentorExpanse, "A6CorruptedExpanseHoodedMentorOpenOrianasDreamSeen",
            "QuestStates 1589 'Speak to the Hooded One.' after 1590 'Return to the Hooded One.'; coming back to him is our choice", requires: ["A6NightmareNPCsRescued"]),
        Seen(Poe2QuestObjects.Dreams[0].Sleeper, Poe2QuestObjects.Dreams[0].SeenFlag, "QuestStates 1548 'Speak to the Hooded One.'; coming near her is our choice"),
        Seen(Poe2QuestObjects.Dreams[1].Sleeper, Poe2QuestObjects.Dreams[1].SeenFlag, "QuestStates 1557 'Speak to the Hooded One.'; coming near him is our choice"),
        Seen(Poe2QuestObjects.Dreams[2].Sleeper, Poe2QuestObjects.Dreams[2].SeenFlag, "QuestStates 1566 'Speak to the Hooded One.'; coming near him is our choice"),
        Seen(Poe2QuestObjects.DreamBarrier, Poe2QuestObjects.DreamBarrierFlag, "the barrier's name; QuestStates 1547 'Find a way to free Asala.'; coming near it is our choice"),
        // Oriana by the swing has no marker: the room's place for the step is she herself.
        Seen("Metadata/NPC/Four_Act6/TheCountess", "A6OrianasDreamOrianaSeen",
            "client: TheCountess.ot's talkable state follows this flag, and her script ends a ProximityTrigger; QuestStates A6Beast 'Speak to Oriana.'"),
        Seen(A6 + "6_6_1/Objects/NexusOfNightmareEntranceQuestFlag", "NexusOfNightmareEntranceSeen",
            "marker name; QuestStates A6Beast 'Enter the Nexus of Nightmare.'"),
    ];

    static readonly ILookup<string, Marker> ByType = All.ToLookup(m => m.Type, StringComparer.OrdinalIgnoreCase);

    /// <summary>The marker of a placed type (the first, of a type with several), or null.</summary>
    public static Marker? Of(string type) => ByType[type].FirstOrDefault();

    /// <summary>The area's marker triggers, one per placed marker (a type placed several times, as the roots' four
    /// blockers, fires from whichever is reached first: the flag excludes the others).</summary>
    public static IEnumerable<Poe2QuestObjects.Trigger> Triggers(IEnumerable<Poe2Areas.PlacedObject> objects) =>
        (from o in objects
        from m in ByType[o.Type]
        where m.Room is null || o.Room?.Contains(m.Room, StringComparison.OrdinalIgnoreCase) == true
        select new Poe2QuestObjects.Trigger(o.X, o.Y, m.Radius, m.Requires, m.Excludes, m.Sets, Later: m.Later))
        .Concat(GeneratorTriggers(objects));

    /// <summary>The triggers of the Sanctum's generators, each with a flag of its own.</summary>
    public static IEnumerable<Poe2QuestObjects.Trigger> GeneratorTriggers(IEnumerable<Poe2Areas.PlacedObject> objects) =>
        objects.Where(o => o.Type == A3 + "3_6_2/Objects/GeneratorSeen").Take(Generators.Length)
            .Select((o, i) => new Poe2QuestObjects.Trigger(o.X, o.Y, CoreReach, [], [Generators[i]], [Generators[i]]));

    /// <summary>What talking to an NPC sets before its options show, by NPC type: the step a click on the NPC itself is.
    /// Leitis in Ogham Village: QuestStates 100 "The Executioner had an imprisoned woman nearby. Free her." (needs
    /// ExecutionerSlain), 99 "You have freed the Executioner's prisoner. Talk to her." (ExecutionerFemaleNPCFreed).
    /// Freeing her is the interaction that opens her dialogue (web:poe2wiki.net "The Trail of Corruption": "Free the
    /// Prisoner", then "Talk to Leitis"); no client file sets the flag.</summary>
    public static readonly IReadOnlyDictionary<string, (string[] Requires, string[] Sets)> OnInteract =
        new Dictionary<string, (string[], string[])>(StringComparer.OrdinalIgnoreCase)
        {
            [Poe2QuestObjects.Leitis] = (["ExecutionerSlain"], ["ExecutionerFemaleNPCFreed"]),
        };

    /// <summary>The flags opening a dialogue with an NPC of this type sets, for these flags (none for most).</summary>
    public static IReadOnlyList<string> InteractFlags(string type, IReadOnlySet<string> flags) =>
        OnInteract.TryGetValue(type, out var r) && r.Requires.All(flags.Contains) && !r.Sets.All(flags.Contains) ? r.Sets : [];
}
