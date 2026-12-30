namespace GameServer.Core.World;

/// <summary>
/// The Act 2 and Act 3 quest triggers the server carries out (wave 103, the Act 2/3 quest audit; the Act 1 ones are
/// <see cref="Poe2QuestTriggers"/>). Every one is used only with Game_POE2_LATER_ACTS=1 (the session's LaterActsTravel),
/// and is keyed by Act 2/3 monsters, NPCs, flags or areas, which only the later acts serve. Sources (build 26744644):
/// QuestStates (FlagsPresent / FlagsMissing per tracker step), NPCTalk, QuestItems, QuestRewardOffers, CaravanStops,
/// WorldAreas and the NPCs' .ot scripts; poe2db's quest page for the rewards.
/// </summary>
public static class Poe2LaterQuests
{
    /// <summary>The quest flags a boss past Act 1 sets: <c>Seen</c> when its fight starts, <c>Kill</c> when it dies.</summary>
    public sealed record BossFlags(string[] Seen, string[] Kill);

    // A boss's variety and its campaign copy (the registry adds both; BossesAct2And3).
    static IEnumerable<(string, BossFlags)> Both(string variety, string? campaign, string[] seen, string[] kill)
    {
        var flags = new BossFlags(seen, kill);
        yield return (variety, flags);
        if (campaign is not null) yield return (campaign, flags);
    }

    const string M = "Metadata/Monsters/";

    /// <summary>
    /// The quest flags of the quest bosses past Act 1, by MonsterVarieties Id. The varieties' own Questflag
    /// (G2_1RathbreakerBossKilled ...) is a first-kill flag no QuestStates row reads; the tracker reads these (QuestStates:
    /// Earning Passage's "Defeat Rathbreaker" needs RathbreakerSeen, "Speak to Zarka" RathbreakerDefeated ...). The real
    /// server sets them from arena triggers the server does not have, so they follow the fight's start and the death, as
    /// Act 1's do (wave 97). Inferences, marked: Tor Gul's fight also sets PerennialKingFleeSeen (Jamanra flees from the
    /// Spires as Tor Gul rises: "Defeat Jamanra atop Deshar" comes before "Defeat Tor Gul" and nothing else sets it), and
    /// Jamanra's death at the Halani Gates sets DesertSandstormSeen (he escapes into the sandstorm; no NPCTalk, area or
    /// item sets it, and Zarka's "Dispelling the Sandstorm" and Asala's "The Horn of the Vastiri" need it, so without it
    /// the act stops there).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, BossFlags> Bosses = new[]
    {
        // Act 2.
        Both(M + "HyenaMonster/RathbreakerBoss", M + "HyenaMonster/RathbreakerBossCampaignSTANDALONE", ["RathbreakerSeen"], ["RathbreakerDefeated"]),
        Both(M + "PerennialKingHumanBoss", M + "PerennialKingHumanBossCampaignSTANDALONE",
            ["OpenTheDesertGatesSeenBoss"], ["OpenTheDesertGatesKilledBoss", "DesertSandstormSeen"]),
        Both(M + "Act2/ForsakenSon", M + "Act2/ForsakenSonCampaignSTANDALONE", ["ForsakenSonSeen"], ["ForsakenSonKilled"]),
        Both(M + "MastodonBoss/MastodonBoss", M + "MastodonBoss/MastodonBossCampaignSTANDALONE", ["MastodonTusksBossSeen"], ["MastodonTusksBossKilled"]),
        Both(M + "BoneCultists/BoneCultist_Necromancer/BoneCultist_NecromancerBoss",
            M + "BoneCultists/BoneCultist_Necromancer/BoneCultist_NecromancerBossCampaignSTANDALONE", ["MastodonTusksBossSeen"], ["BonePitsNecromancerBossKilled"]),
        Both(M + "TitanBoss/TitanBoss", M + "TitanBoss/TitanBossCampaignSTANDALONE_", ["FlameRubyBossSeen"], ["TitanQuestBossKilled"]),
        Both(M + "GiantSnakeSkeletonBoss/GiantSkeletonSnakeBoss_", M + "GiantSnakeSkeletonBoss/GiantSkeletonSnakeBossCampaignSTANDALONE",
            ["PerennialKingFleeSeen", "GiantSkeletonSnakeBossSeen"], ["GiantSkeletonSnakeBossDefeated"]),
        Both(M + "RudjaDreadEngineer/RudjaDreadEngineer", M + "RudjaDreadEngineer/RudjaDreadEngineerCampaignSTANDALONE", ["RudjaFoundrySeen"], ["RudjaFoundryDefeated"]),
        Both(M + "PerennialKingStage2/PerennialKing", null, ["PerennialKingFinalSeen"], ["A2PerennialKingSlain", "PerennialKingFinalDefeated"]),
        // Act 3.
        Both(M + "ChimeraWetlandsBoss/ChimeraWetlandsBoss", M + "ChimeraWetlandsBoss/ChimeraWetlandsBossCampaignSTANDALONE",
            ["ChimeralWetlandBossSeen"], ["ChimeralWetlandsBossDefeated"]),
        Both(M + "VaalBossStatue/VaalStatueBoss", M + "VaalBossStatue/VaalStatueBossCampaignSTANDALONE", ["MachinariumBossSeen"], ["MachinariumBossDefeated"]),
        Both(M + "IgnagdukBogWitch/IgnagdukBogWitch", M + "IgnagdukBogWitch/IgnagdukBogWitchCampaignSTANDALONE", ["BogWitchSeen"], ["BogWitchKilled"]),
        Both(M + "VaalForgeMaster/VaalForgemaster", null, ["TreasureVaultBossSeen"], ["TreasureVaultBossDefeated", "TreasureVaultBossDefeatedJustNow"]),
        Both(M + "QueenOfFilth/QueenofFilfthBoss_", M + "QueenOfFilth/QueenofFilfthBossCampaignSTANDALONE", ["QueenOfFilthSeen"], ["QueenOfFilthDefeated"]),
        Both(M + "VaalSunWorshipper/VaalSunWorshipperBoss", M + "VaalSunWorshipper/VaalSunWorshipperBossCampaignSTANDALONE", ["SunWorshipperBossSeen"], ["G3_12KilledBoss"]),
        Both(M + "VaalMonsters/ViperNapuatzi/ViperNapuatzi", null, ["ViperNapuatziSeen"], ["ViperNapuatziKilled"]),
        // Doryani hands over to his mech at half life (BossesAct2And3: NextVariety); the mech's death is "Doryani defeated".
        Both(M + "Doryani/DoryaniInThePast/DoryaniPast", null, ["DoryaniSeen"], []),
        Both(M + "DoryaniMechSuit/DoryaniMech", null, ["DoryaniSeen"], ["DoryaniDefeated"]),
        // Act 4 (QuestStates rows 325-544; every flag by the row that names it). The rows read "...JustNow" flags as "the
        // boss is dead, now do this"; when the real server clears them is not known, so like the Treasure Vault's they stay.
        Both(M + "Goblins/GoblinGiantBoss/GoblinGiantBoss", null, ["G4_1_2-GoblinGiantSpearMainSeen"], ["Act4GoblinGiantBossKilledJustNow"]),
        Both(M + "Pirates/CaptainRothBoss", null, ["Act4CaptainHartlinSeen"], ["Act4CaptainHartlinKilledJustNow"]),
        Both(M + "GreatWhiteOne/GreatWhiteOne", null, ["Act4GreatWhiteOneSeen"], ["Act4GreatWhiteOneDefeated"]),
        Both(M + "SirenMonster/SirenBoss", null, ["Act4SirenSeen"], ["Act4SirenKilledJustNow"]),
        Both(M + "YamaBoss/YamaBoss", null, ["HallsOfDeadYamaTransformSeen"], ["HallsOfDeadYamaDefeated"]),
        Both(M + "PrisonerBoss/PrisonerBoss", null, ["Act4PrisonerSeen"], ["Act4PrisonerKilledJustNow"]),
        Both(M + "Bird2/MutantBird2NOUltimatum", null, ["G4_7-ScourgeSkiesTrophySeen"], ["G4_7-ScourgeSkiesTrophyKilledJustNow"]),
        Both(M + "TwilightOrderSoldiers/TwilightOrderGuardBoss", null, ["ArastasGuardBossSeen"], ["ArastasGuardBossKilled"]),
        Both(M + "TwilightOrder/TwilightOrderExcavationOverlord/TwilightOrderOverlord", null, ["ExcavationFirstHeraldSeen"], ["ExcavationFirstHeraldDefeated"]),
        // Tavakai in three forms (Poe2BossesLate.NextForms): the first's change sets Act4KaruiCaptainPhase1To2Chase ("Follow
        // Tavakai."), the second's fight ends that step, the third's death is Tavakai's. Act4BossDefeated (RequiredFlags of
        // Oriath Harbour, QuestStates 489) has no other source. Nor has Act4CompleteGoToInterlude ("Return to Kingsmarch.", which
        // the way to Oriath needs): it follows the Hooded One's cure, a scene of the fight's controller that is not served, so it
        // comes with the death (ours).
        Both(M + "KaruiChieftain/KaruiCaptainBoss", null, ["Act4BossSeen"], []),
        Both(M + "KaruiChieftain/KaruiCaptainBoss_2", null, ["Act4KaruiCaptainPhase1To2ChaseDone"], []),
        Both(M + "KaruiChieftain/KaruiCaptainBoss_3", null, [], ["Act4BossDefeatedJustNow", "Act4BossDefeated", "Act4CompleteGoToInterlude"]),
        // Act 5 (QuestStates rows 543-657).
        Both(M + "TwilightOrder/TwilightOrderHarbourGuard/HarbourGuardBoss", null, ["TwilightOrderBossBruteSeen"], []),
        Both(M + "RatKing/RatKing", null, ["CisternRatKingEngaged"], []),
        Both(M + "DwarvenPipeCaster/DwarvenPipeBoss", null, ["Act5DenOfPleasureBossSeen"], ["Act5DenOfPleasureBossKilledJustNow"]),
        Both(M + "CyclopsMiniBoss/CyclopsBoss_", null, ["Act5GladiatorArenaBossSeen"], ["Act5GladiatorArenaBossKilledJustNow"]),
        Both(M + "PrimordialBlightedCore/PrimordialBlightedCore", null, ["Act5BlightedCoreSeen"], ["Act5BlightedCoreKilled"]),
        Both(M + "PrimordialBlightBoss/PrimordialBlightBoss", null, ["Act5BlightedBossEngaged"], ["Act5BlightedBossKilled"]),
        Both(M + "GemlingPetMiniboss/GemlingBoss", null, ["DominusEstateGemlingEngaged"], ["DominusEstateGemlingDefeated"]),
        Both(M + "EssiePaulius/EssiePaulius_Paulius", null, ["Act5CradleSarcophagusSeen"], ["CradleOfTheNineBossDefeatedJustNow"]),
        Both(M + "TwilightOrderHighPriest/TwilightOrderHighPriestBoss", null, ["ProcessionBossSeen"], []),
        Both(M + "TwilightOrder/TwilightOrderTenderizer/TwilightOrderTenderizer", null, ["NobleTerracesBossSeen"], ["NobleTerracesBossDefeatedJustNow"]),
        Both(M + "Domerius/LumeriusBoss", null, ["LumeriusBossSeen"], ["Act5BossDefeatedJustNow"]),
        // Act 6 (QuestStates rows 1544-1584).
        Both(M + "Asala/AsalaDreamBoss", null, ["AsalasNightmareBossSeen"], ["AsalasNightmareBossKilledJustNow"]),
        Both(M + "Doryani/DoryaniDreamVersion/DreamDoryani", null, ["DoryaniNightmareBossSeen"], ["DoryaniNightmareBossKilledJustNow"]),
        Both(M + "KaruiJadePalaceBoss/TavakaiDreamBoss", null, ["TavakaiNightmareBossSeen"], ["TavakaiNightmareBossKilledJustNow"]),
        Both(M + "TwilightCountessOrder/CountessDreamBoss", null, ["CountessArenaEntered"], ["OrianaDefeatedJustNow"]),
        Both(M + "TheBeast/Phase1/TheBeastPhase1", null, ["Act6BeastBossSeen"], []),
        Both(M + "TheBeast/Phase2/TheBeastPhase2_", null, ["Act6BeastBossSeen"], []),
        Both(M + "TheBeast/Phase3/TheBeastPhase3", null, [], ["Act6BeastKilledJustNow"]),
    }.SelectMany(x => x).ToDictionary(x => x.Item1, x => x.Item2, StringComparer.OrdinalIgnoreCase);

    /// <summary>The flags a boss of this variety sets when its fight starts (none for any other monster).</summary>
    public static IReadOnlyList<string> SeenFlags(string? variety) => variety is not null && Bosses.TryGetValue(variety, out var b) ? b.Seen : [];

    /// <summary>The flags a boss of this variety sets when it dies (none for any other monster).</summary>
    public static IReadOnlyList<string> KillFlags(string? variety) => variety is not null && Bosses.TryGetValue(variety, out var b) ? b.Kill : [];

    const string Q2 = "Metadata/Items/QuestItems/Gallows/Act2/", Q3 = "Metadata/Items/QuestItems/Gallows/Act3/",
        Q4 = "Metadata/Items/QuestItems/Gallows/Act4/", Q5 = "Metadata/Items/QuestItems/Gallows/Act5/";

    /// <summary>
    /// The quest item a boss past Act 1 drops, by MonsterVarieties Id (as Act 1's <see cref="Poe2Drops.BossQuestItems"/>):
    /// the tracker step after each kill names it ("Pick up the Flame Ruby", "Pick up the Large Soul Core", "Pick up the
    /// Temple Door Idol", "Pick up Ignagduk's Ghastly Spear", "Pick up The Hammer of Kamasa", Ekbab: "Retrieve the
    /// Mastodon Tusks"); Balbala's Barya is Balbala's (AscentToPower2 gives a replacement); the Books of Specialisation
    /// by their QuestItems names (SerpentClanCasterBossDrop: Kabala, Constrictor Queen; QuadrillaSkillBook: Mighty
    /// Silverfist). The Essence of Water drops from the Water Goddess' burning, not a boss (<see cref="GoddessBurn"/>), and the two Clan Relics
    /// lie with an ordinary monster at their markers (Poe2QuestObjects.DropMarkers): not here. Acts 4 and 5: only the items a tracker step asks for at once after the kill
    /// (QuestStates 460 "Pick up the Verisium Ingots", 443 the Shark Fin, 527 the Silver Coin, 634 Veronica, 643 the Book of
    /// Specialisation). The Shark Fin falls whether Kaimana asked for it or not: QuestStates 442 "Find a use for the Shark Fin"
    /// needs GreatWhiteOneDropHeld alone, and her NPCTalk option 3 takes a fin she never asked for. Not by name alone: Tujen gives the Blind Beast's tome (row 452), Doryani the Beast's book (855).
    /// Oriana's book is named by no step: that her death gives it is from the web (Maxroll's "Permanent stats from the campaign", December 2026).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> BossQuestItems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [M + "TitanBoss/TitanBoss"] = Q2 + "EyeOfTheTitan",
        [M + "TitanBoss/TitanBossCampaignSTANDALONE_"] = Q2 + "EyeOfTheTitan",
        [M + "MastodonBoss/MastodonBoss"] = Q2 + "MastodonTusks",
        [M + "MastodonBoss/MastodonBossCampaignSTANDALONE"] = Q2 + "MastodonTusks",
        [M + "Balbala/Balbala"] = "Metadata/Items/QuestItems/Sanctum/SanctumKeyQuest",
        [M + "Balbala/BalbalaCampaignSTANDALONE_"] = "Metadata/Items/QuestItems/Sanctum/SanctumKeyQuest",
        [M + "SerpentClanMonster/SerpentClanCasterBoss"] = Q2 + "SerpentClanCasterBossDrop",
        [M + "VaalBossStatue/VaalStatueBoss"] = Q3 + "VaalSoulGem",
        [M + "VaalBossStatue/VaalStatueBossCampaignSTANDALONE"] = Q3 + "VaalSoulGem",
        [M + "IgnagdukBogWitch/IgnagdukBogWitch"] = Q3 + "BogWitchBroom",
        [M + "IgnagdukBogWitch/IgnagdukBogWitchCampaignSTANDALONE"] = Q3 + "BogWitchBroom",
        [M + "VaalForgeMaster/VaalForgemaster"] = Q3 + "VaalForgermasterHammer",
        [M + "QueenOfFilth/QueenofFilfthBoss_"] = Q3 + "ZigguratDoorKey",
        [M + "QueenOfFilth/QueenofFilfthBossCampaignSTANDALONE"] = Q3 + "ZigguratDoorKey",
        [M + "Quadrilla/QuadrillaBoss"] = Q3 + "QuadrillaSkillBook",
        [M + "Quadrilla/QuadrillaBossCampaignSTANDALONE"] = Q3 + "QuadrillaSkillBook",
        [M + "Pirates/CaptainRothBoss"] = Q4 + "Verisium",
        [M + "GreatWhiteOne/GreatWhiteOne"] = Q4 + "GreatWhiteOneDrop",
        [M + "YamaBoss/YamaBoss"] = Q4 + "BlankTattoo4",
        [M + "CyclopsMiniBoss/CyclopsBoss_"] = Q5 + "CyclopsBossDrop",
        [M + "DwarvenPipeCaster/DwarvenPipeBoss"] = Q5 + "DwarvenPipeBossSkillBook",
        [M + "TwilightCountessOrder/CountessDreamBoss"] = "Metadata/Items/QuestItems/Gallows/Act6/OrianaSkillBook",
    };

    /// <summary>
    /// The item a boss drops for good (its QuestItems row's used flag has a QuestStaticRewards row), beside its
    /// <see cref="BossQuestItems"/> one: Blackjaw's Flame Core (+10% fire resistance) and Ignagduk's
    /// Gemrot Skull (+30 spirit). That these two bosses hold them is the text of their map pins (MapPins: Jiquani's Machinarium
    /// and the Azak Bog). The Blighted Revulsion's Gemcrust Skull (+40 spirit): QuestStates 655 "Pick up the Gemcrust Skull" follows
    /// 656 "Defeat the Blighted Revulsion", and the Heart has the modifier MonsterNoDropsOrExperience.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> BossRewardItems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [M + "BlackJawSuperunique/BlackJaw"] = Q3 + "SoulCoreConsumable",
        [M + "BlackJawSuperunique/BlackJawCampaignSTANDALONE"] = Q3 + "SoulCoreConsumable",
        [M + "IgnagdukBogWitch/IgnagdukBogWitch"] = Q2 + "SpiritDraught2",
        [M + "IgnagdukBogWitch/IgnagdukBogWitchCampaignSTANDALONE"] = Q2 + "SpiritDraught2",
        [M + "PrimordialBlightBoss/PrimordialBlightBoss"] = Q3 + "SpiritDraught3",
    };

    /// <summary>
    /// "Ignite the Goddess" (ClientStrings G2WaterGoddessBurn): the object the shrine's room places on the Water Goddess
    /// (2_4_2/Rooms/Unique/boss_01.arm, build 27491293; every generated Buried Shrines level has one). Its .ot is not
    /// targetable until it transitions, which her plea does here. The Everburning Cinders (WaterGoddess_Fire), which her
    /// plea's script still names, are placed by none of those levels.
    /// <para>From the files: the goddess' <c>burned</c> state plays her burn_01 and leaves her charred and not targetable
    /// (a later entry creates her so), and the tracker goes from <see cref="GoddessBurned"/> ("Witness the Water Goddess
    /// being put to rest") to <see cref="EssenceDropped"/> ("Pick up the Essence of Water"). Ours, as no file says it:
    /// that the click sets the first flag, that the Essence falls when burn_01 ends, and where it falls.</para>
    /// </summary>
    public const string GoddessBurn = "Metadata/QuestObjects/Four_Act2/WaterGoddess_BurnInteract";

    public const string GoddessPlea = "WaterGoddessPleaMade", GoddessBurned = "WaterGoddessBurned", EssenceDropped = "WaterGoddessEssenceDropped";

    /// <summary>The Essence of Water, which Zarka's option 6 takes.</summary>
    public const string Essence = Q2 + "EssenceOfTheWaterGod";

    /// <summary>The goddess' NPC types: the level's tiles place the last two, on the same cell.</summary>
    public static readonly IReadOnlyList<string> Goddesses =
        ["Metadata/NPC/Four_Act2/WaterGoddess", "Metadata/NPC/Four_Act2/WaterGoddessUnnamed", "Metadata/NPC/Four_Act2/WaterGoddessNamed"];

    /// <summary>burn_01 of Art/Models/NPC/WaterGoddess/rig.amd ("once", 10000 ms).</summary>
    public const int GoddessBurnMs = 10000;

    /// <summary>How near (cells) the player must be for the Essence to fall. Ours: it then falls where they can walk.</summary>
    public const int EssenceRadius = 50;

    /// <summary>interaction_distance_override of <see cref="GoddessBurn"/> and of the two placed goddesses: they stand on
    /// an altar whose nearest walkable cell in front is 25 cells away.</summary>
    public const int GoddessReach = 32;

    /// <summary>How near a click brings the player to an object of this type, or null for the usual reach.</summary>
    public static int? Reach(string type) =>
        string.Equals(type, GoddessBurn, StringComparison.OrdinalIgnoreCase)
        || Goddesses.Skip(1).Contains(type, StringComparer.OrdinalIgnoreCase) ? GoddessReach : null;

    /// <summary>
    /// Flags another flag brings with it. A quest item handed to an NPC whose dialogue flag is not the item's QuestItems
    /// "used" flag: Zarka's "The Flame Ruby" sets ZarkaA2RubyReceived, but "Take the Horn of the Vastiri" (QuestStates)
    /// needs EyeOfTheTitanUsed, EssenceOfTheWaterGodUsed and MastodonTusksUnavailable, which nothing else sets; with the
    /// used flag the item leaves the inventory (wave 97's delivery). Shambrin's SuicideNoteDelivered likewise uses the
    /// Final Letter (SuicideNoteUnavailable). And the "held before" flags, which Zarka's "The Trial of the Sekhemas"
    /// (SanctumKeyHeldBefore) and the Trials of Chaos tracker (UltimatumKeyHeldBefore) need: set with the key's held flag.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> Implied = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["ZarkaA2RubyReceived"] = ["EyeOfTheTitanUsed"],
        ["ZarkaA2TusksReceived"] = ["MastodonTusksUnavailable"],
        ["ZarkaA2EssenceReceived"] = ["EssenceOfTheWaterGodUsed"],
        ["SuicideNoteDelivered"] = ["SuicideNoteUnavailable"],
        ["SanctumIntroNewHaveQuestTexts"] = ["SanctumKeyHeldBefore"],
        // The Trial of the Ancestors: QuestStates "Explore further into the Halls of the Dead" comes right after "Pick up the Silver
        // Coin", and "Quest Complete" asks for Tattoo4Used while the tattoo's own used flag is A4Tattoo4Used.
        ["BlankTattoo4Held"] = ["HallsOfDeadContinueForward"],
        ["A4Tattoo4Used"] = ["Tattoo4Used"],
        ["UltimatumQuestKeyHeld"] = ["UltimatumKeyHeldBefore"],
        // Recorded in one message with it (28 Dec 2026, 1.0.1).
        ["ConquerorsReforgingHammerHeld"] = ["ConquerorsReforgingHammerHeldBefore"],
        // QuestStates 456 "Use the runed Verisium spikes to free Freya Hartlin" follows her talk about them, which sets the first. Ours.
        ["ImposterWomanShoutAboutSpikesSeen"] = ["Act4FreyaSpokenToWithRuneSpikes"],
        // The Cradle: a player who meets Essie before the ceremony has ended has passed its step. Act5CradleTransferSeen, which
        // the town's gossip needs, has no source in the client's files: with the Hooded One's talk that ends the sequence (ours).
        ["CradleEssieSeen"] = ["Act5CradleWitnessCeremony"],
        ["Act5CradleSequenceComplete"] = ["Act5CradleTransferSeen"],
        // The town's Hooded One changes with this flag (Positioned, MinimapIcon), which only the boss' death can mean.
        ["CradleOfTheNineBossDefeatedJustNow"] = ["CradleOfTheNineBossDefeated"],
        // The Hooded One comes when Lumerius has fallen: no file says what sets his flag, and nothing else is left to do there
        // (QuestStates 543 "Witness Oriana and the Beast." is the step of the boss' death; 542 is Act 6's town). Ours.
        ["Act5BossDefeatedJustNow"] = ["Act5HoodedMentorSummonedLumerius"],
    };

    /// <summary>Those of <see cref="Implied"/> whose implied flag takes a quest item from the player.</summary>
    public static readonly IReadOnlySet<string> HandIns = new HashSet<string>(StringComparer.Ordinal)
        { "ZarkaA2RubyReceived", "ZarkaA2TusksReceived", "ZarkaA2EssenceReceived", "SuicideNoteDelivered" };

    /// <summary>The flags with the ones they imply (<see cref="Implied"/>), in order, without repeats.</summary>
    public static IReadOnlyList<string> WithImplied(IEnumerable<string> flags) =>
        [.. flags.SelectMany(f => Implied.TryGetValue(f, out var more) ? [f, .. more] : new[] { f }).Distinct(StringComparer.Ordinal)];

    /// <summary>The deaths that each bring a piece of the Precursor's Weapon (Act 4): QuestStates 361-364 pair these four bosses
    /// with the Hooded One's coming for a piece.</summary>
    public static readonly IReadOnlyList<string> WeaponPieceKills =
        ["Act4GoblinGiantBossKilledJustNow", "Act4PrisonerKilledJustNow", "G4_7-ScourgeSkiesTrophyKilledJustNow", "Act4SirenKilledJustNow"];

    /// <summary>The flags of the weapon pieces a character with these flags has (QuestStates 352-367): Act4WeaponPiecesObtained1 to
    /// 3, one per death of <see cref="WeaponPieceKills"/>, and SpearPieceBossKilledFirstTime with the first, whose rows send the
    /// player to the Hooded One. Only the missing ones.</summary>
    public static IReadOnlyList<string> WeaponPieces(IReadOnlySet<string> flags)
    {
        int pieces = Math.Min(3, WeaponPieceKills.Count(flags.Contains));
        return pieces == 0 ? [] : [.. Enumerable.Range(1, pieces).Select(n => $"Act4WeaponPiecesObtained{n}").Append("SpearPieceBossKilledFirstTime")
            .Where(f => !flags.Contains(f))];
    }

    /// <summary>What a character with these flags has a count of: the weapon's pieces, and the torn maps Dannig has taken
    /// (QuestStates 510, 505, 500 and 495: "the first piece" to "the final piece", whichever it is).</summary>
    public static IReadOnlyList<string> Counted(IReadOnlySet<string> flags) =>
        [.. WeaponPieces(flags), .. Enumerable.Range(1, Enumerable.Range(1, 4).Count(n => flags.Contains($"Act4MapFragment{n}Used")))
            .Select(n => $"Act4TreasureMapsTurnedIn{n}").Where(f => !flags.Contains(f))];

    /// <summary>
    /// Quest items handed over by a dialogue flag although they have no "used" flag (QuestItems: the Hammer of Kamasa) or
    /// a later one (the Corpse-snake Venom: its used flag is Servi's reward option's): Oswald's "The Hammer"
    /// (TreasureVaultHamerDelivered) and Servi's "Poison Alchemy" (CrazySnakeLadyPotionDelivered) take them. The Boat Charter goes
    /// with its used flag, MakoruSetSail; Makoru's hire takes it with its other flag from a character who reached an island before.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> HandedOver = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["TreasureVaultHamerDelivered"] = Q3 + "VaalForgermasterHammer",
        ["CrazySnakeLadyPotionDelivered"] = Q3 + "SnakeLadyPotion",
        ["Act4TownIntroComplete"] = Q4 + "BoatCharter",
    };

    /// <summary>The client's NPC globals the Act 3 scripts force a dialogue with (AlvaSanctum.ot and DoryaniPast.ot set
    /// them in on_construction_complete).</summary>
    public static readonly IReadOnlyDictionary<string, string> ForcedNpcTypes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["alva_chamber"] = "AlvaSanctum",
        ["doryani_chamber"] = "DoryaniPast",
    };

    /// <summary>
    /// The flags entering an area grants (<see cref="Poe2Quests.GrantedFlags"/>) as the later acts need them. NEVER_SET
    /// is never granted: G2_11 and G3_15 (RequiredFlags NEVER_SET) granted it, and with it options meant never to show
    /// ("Asala" gossip, the endgame rewards' NEVER_SET rows) would. An Act 2, 3 or 4 town does not grant the visit flag of
    /// a connection that needs flags of its own: quests.py's "first area" rule (Act 1's camp grants Visited-G1_1) made the
    /// caravan grant Visited-G2_13, which put Ascent to Power's "Find a Relic Altar" in the tracker on boarding, and
    /// Visited-G2_11 (a NEVER_SET area). Kingsmarch marked six islands visited the same way, Plunder's Point included ("Explore Shrike Island" before
    /// sailing); their pins need Visited-G4_Town only (MapPins QuestFlags1). Past Act 1 a flag that a boss's death sets
    /// (<paramref name="killFlags"/>: the bosses the server fights) is not granted either: an area behind a boss is entered
    /// without its fight only by a way the game does not have, and the boss would count as beaten.
    /// </summary>
    public static IReadOnlyList<string> Granted(Poe2Quests quests, Poe2Areas.Area area, IReadOnlySet<string>? killFlags = null)
    {
        var granted = quests.GrantedFlags(area.Id).Where(f => f != NeverSet && (area.Act <= 1 || killFlags?.Contains(f) != true));
        if (area.Town && area.Act is >= 2 and <= 6)
        {
            var needy = area.Connections.Where(c => c != area.Id && quests.GrantedFlags(c).Count > 0)
                .SelectMany(quests.EnteredFlags).ToHashSet(StringComparer.Ordinal);
            // The unused Precursor Forge (1.0.1) has no connection in the served town graph.
            // Do not mark it visited on arriving in Kingsmarch.
            granted = granted.Where(f => !needy.Contains(f) && !(area.Id == "G4_town" && f == "Visited-G4_12"));
        }
        return [.. granted];
    }

    /// <summary>The flags the deaths of a table's bosses set: their varieties' own and the tracker's (<see cref="Bosses"/>).</summary>
    public static IReadOnlySet<string> KillFlagsOf(IEnumerable<Poe2Bosses.Boss> bosses) =>
        bosses.SelectMany(b => b.KillFlag is { } own ? KillFlags(b.Id).Append(own) : KillFlags(b.Id)).ToHashSet(StringComparer.Ordinal);

    public const string NeverSet = "NEVER_SET";
}
