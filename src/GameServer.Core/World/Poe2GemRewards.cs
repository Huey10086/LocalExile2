using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The uncut gems a character gets once from a named monster or chest of the campaign (PORTING-POE2.md, wave 67, "One-time uncut
/// gems"). The client has a quest flag for each ("RustKingUncutSkillGemAcquired") and its MapPins name the area and the monster
/// or chest that belongs to it; the flag makes the map show it as done. The kind and the level are in no table of the client:
/// they are from the web (players' reward lists), and each level is one the client's drop levels of the gems give for the
/// source's level, with or without a unique monster's two levels more. The flag's own name does not decide the kind: three say
/// "SupportGem" where the lists agree on a skill gem.
/// </summary>
public static class Poe2GemRewards
{
    /// <param name="Source">The monster's variety or the chest's type.</param>
    /// <param name="Flag">The quest flag that is set when the gem is picked up.</param>
    /// <param name="Kind">Which uncut gem (<see cref="Poe2Gems.Uncut"/>), web.</param>
    /// <param name="Tier">Its level, web.</param>
    public sealed record Reward(string Area, string Source, string Flag, string Kind, int Tier);

    const string M = "Metadata/Monsters/", C = "Metadata/Chests/";

    public static readonly IReadOnlyList<Reward> All =
    [
        new("G1_2", "Metadata/Terrain/Gallows/Act1/1_2/Objects/CampsiteChest", "ClearfellCampsiteGemAcquired", Poe2Gems.SkillKind, 1),
        new("G1_3", M + "MudBurrower/MudBurrowerHeadBoss", "DevourerSkillGemPickedUp", Poe2Gems.SkillKind, 2),
        new("G1_4", M + "CarnivorousPlantEater/OldForest/CarnivorousPlantEaterOldForest_", "OldForestBossSupportGemAcquired", Poe2Gems.SkillKind, 2),
        new("G1_4", M + "BansheeRemake/WitchHutBanshee", "WitchRareMonsterUncutSupportGemAcquired", Poe2Gems.SupportKind, 1),
        new("G1_5", M + "RustKing/TheRustKingBoss", "RustKingUncutSkillGemAcquired", Poe2Gems.SkillKind, 3),
        new("G1_6", M + "BeehiveBehemoth/FungusBehemoth", "GrimTangleBossSupportGemAcquired", Poe2Gems.SupportKind, 1),
        new("G1_11", Poe2ArenaTests.Treant, "StoneHengeGemAcquired", Poe2Gems.SupportKind, 1),   // the Dryadic Ritual; no page has the level
        // Recorded on the official server, 28 Dec, 1.0.1, once: the gem and, 9 s later when it was picked up, the flag.
        new("G1_11", M + "CrowBell/CrowBellBoss_", "G1_11HuntingGroundsSkillGemPickedUp", Poe2Gems.SkillKind, 3),
        new("G1_7", M + "BitterGuy/BitterGuyBoss", "BitterGuyUncutSupportGemAcquired", Poe2Gems.SkillKind, 3),
        new("G1_9", C + "MausoleumChestTrapped", "TombGemAcquired", Poe2Gems.SupportKind, 1),
        new("G1_13_1", M + "RabidFeralDogMonster/RabidDogLargeFarmlands", "FarmlandsSupportGemAcquired", Poe2Gems.SkillKind, 4),
        new("G1_13_2", M + "GuillotineExecutioner/GuillotineExecutioner", "OghamVillageExecutionerSupportGemPickedUp", Poe2Gems.SupportKind, 1),
        // The hanged man (both pages): the flag comes with his fall, so the gem is not there a second time.
        new("G1_14", Poe2QuestObjects.HangingBody, Poe2QuestObjects.BodyDropped, Poe2Gems.SupportKind, 1),
        new("G2_2", M + "Balbala/Balbala", "BalbalaSkillGemPickedUp", Poe2Gems.SkillKind, 6),   // no list has the level: both readings of the drop level give 6
        new("G2_2", C + "TraitorsPassageChestLandmark", "G2_2LandmarkChestUncutSkillGemPickedUp", Poe2Gems.SkillKind, 6),
        new("G2_4_2", C + "KethLowerTempleDistrictReward", "LowerTempleDistrictGemPickedUp", Poe2Gems.SpiritKind, 6),
        new("G2_5_1", C + "EffigyRewardChest", "MastodonRewardRoomGemPickedUp", Poe2Gems.SupportKind, 2),   // Maxroll's "Campaign Secrets" has 1, its walkthrough 2: the drop levels give 2
        new("G2_9_1", "Metadata/Terrain/Gallows/Act2/2_9/Objects/TrappedChest", "MournersPathGemAcquired", Poe2Gems.SupportKind, 2),
        new("G2_10_2", M + "RudjaDreadEngineer/RudjaDreadEngineer", "FoundryBossGemPickedUp", Poe2Gems.SkillKind, 6),
        new("G3_1", M + "TwigMonsters/DredgeFiendShamanBoss", "RootEdgeBossGemAcquired", Poe2Gems.SkillKind, 9),
        new("G3_5", M + "ChimeraWetlandsBoss/ChimeraWetlandsBoss", "ChimeralWetlandsBossGemAcquired", Poe2Gems.SkillKind, 9),
        new("G3_12", M + "VaalSunWorshipper/VaalSunWorshipperBoss", "KaazuliGemAcquired", Poe2Gems.SkillKind, 11),
    ];

    /// <param name="Item">The item's type; null when it is drawn from <paramref name="OneOf"/> or <paramref name="Classes"/>.</param>
    /// <param name="OneOf">Types of which it is one, each as likely (ours).</param>
    /// <param name="Classes">ItemClasses Ids of which it is any base the source's level reaches (<see cref="Poe2Drops.GearBases"/>).</param>
    /// <param name="With">A further item that comes with it; the flag is that of the first.</param>
    /// <param name="Twin">The other monster of a pair: only the death of the second of them gives the item.</param>
    /// <param name="BothDead">Flags of the pair's defeat.</param>
    public sealed record ItemReward(string Area, string Source, string Flag, string? Item = null, IReadOnlyList<string>? OneOf = null,
        IReadOnlyList<string>? Classes = null, ItemRarity Rarity = ItemRarity.Normal, string? With = null, string? Twin = null,
        IReadOnlyList<string>? BothDead = null, bool OfArea = false, bool Recorded = false);

    /// <summary>Env <c>Game_POE2_RECORDED_REWARDS</c>, on unless "0": the one-time items seen on the official server (28 Dec 2026, 1.0.1), each ONCE: the
    /// item from the drop that stayed reserved for 24 days, the flag from the recording at its pick-up (but the prowler's, whose ring was
    /// left: its flag is by name).</summary>
    public static bool Recorded { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RECORDED_REWARDS") != "0";

    // The supply chest's first items. The other areas' were not opened on the official server; the client has a flag for each of them too.
    static ItemReward Supplies(string area, string item, ItemRarity rarity = ItemRarity.Normal) =>
        new(area, Poe2SupplyCamps.ChestType, "LeagueSpecificRewardConquerors" + area, "Metadata/Items/" + item, Rarity: rarity, Recorded: true);

    /// <summary>A bell and what falls from it when it is rung: an orb for each flag, set when that orb is picked up.</summary>
    public sealed record BellReward(string Bell, string Item, IReadOnlyList<string> Flags);

    static BellReward Rung(string bell, string item, string flags) => new(bell, "Metadata/Items/Currency/" + item, [flags + "Reward1", flags + "Reward2", flags + "Reward3"]);

    /// <summary>The bells of Arastas: "3 Regal Orbs", "3 Exalted Orbs" (web, Maxroll's "Campaign Walkthrough"), one for each of the
    /// client's three flags. The Domes' three have the same flags; the orbs are the names of the bells, for Regal the Greater one
    /// (web, a levelling guide of Act 5, which gives no number: three is inferred from the flags).</summary>
    public static readonly IReadOnlyList<BellReward> Bells =
    [
        Rung(Poe2QuestObjects.ArastasBell + "Exalted", "CurrencyAddModToRare", "TwilightExaltedBell"),
        Rung(Poe2QuestObjects.ArastasBell + "Regal", "CurrencyUpgradeMagicToRare", "TwilightRegalBell"),
        Rung(Poe2QuestObjects.DomesBell + "Chance", "CurrencyUpgradeRandomly", "Act5NobleTerracesChanceBell"),
        Rung(Poe2QuestObjects.DomesBell + "Alchemy", "CurrencyUpgradeToRare", "Act5NobleTerracesAlchemyBell"),
        Rung(Poe2QuestObjects.DomesBell + "Regal", "CurrencyUpgradeMagicToRare2", "Act5NobleTerracesRegalBell"),
    ];

    const string Magmanore = M + "SaltGolem/SaltGolemVolcanicMiniboss", Sulphirox = M + "SaltGolem/SaltGolemSulphiteMiniboss";
    static readonly string[] MagmaTwins = ["VolcanoRattlecageKilled", "VolcanicWarrensRattlecageLandmarkComplete"];

    const string Hunin = M + "VultureZombie/GrimdropGrappleclawLightning", Mugin = M + "VultureZombie/GrimdropGrappleclawCold";

    /// <summary>The key of a Trial of the Sekhemas. Its .it has no component but Base, which holds the level of the area it is from (not that of the rare monster that drops it, one more).</summary>
    public const string DjinnBarya = "Metadata/Items/Sanctum/SanctumKey";

    static readonly string[] Armour = ["Body Armour", "Helmet", "Gloves", "Boots", "TowerShield", "Buckler", "Focus", "Targe", "CrestShield"],
        Weapons = ["One Hand Mace", "Two Hand Mace", "Warstaff", "Crossbow", "Spear", "Bow", "Two Hand Sword", "Talisman", "One Hand Sword", "Dagger",
            "Wand", "Staff", "Sceptre", "One Hand Axe", "Flail", "Two Hand Axe", "Claw"];

    static readonly string[] LesserRunes = [.. new[] { "Fire", "Cold", "Lightning", "Enhance", "Life", "Mana", "LifeRecovery", "ManaRecovery", "Stun", "Accuracy",
        "Strength", "Dexterity", "Intelligence", "Physical", "Ward1", "Ward2" }.Select(r => $"Metadata/Items/SoulCores/Rune{r}Lesser")];

    /// <summary>The item a reward gives at an area or item level, or null when the item types lack it.</summary>
    public static Item? Roll(ItemReward reward, IReadOnlyDictionary<string, Poe2Items.ItemType> types, Poe2ModTable mods, int itemLevel, Random random)
    {
        IReadOnlyList<Poe2Items.ItemType> pool = reward.Classes is { } classes
            ? [.. Poe2Drops.GearBases(types, itemLevel).Where(b => classes.Contains(b.ClassName))]
            : [.. (reward.OneOf ?? [reward.Item!]).Where(types.ContainsKey).Select(id => types[id])];
        if (pool.Count == 0) return null;
        var type = pool.Count == 1 ? pool[0] : pool[random.Next(pool.Count)];
        if (type.Components.Contains("UltimatumKey") || type.Id == DjinnBarya) return Poe2Items.Create(type, 1) with { ItemLevel = (byte)Math.Clamp(itemLevel, 1, 100) };
        if (type.ItemClass is null || !type.Components.Contains("Mods")) return Poe2Items.Create(type, 1);
        var item = Poe2Items.Create(type, 1, random) with { ItemLevel = (byte)Math.Clamp(itemLevel, 1, 100), RequiredLevel = type.DropLevel };
        return reward.Rarity == ItemRarity.Normal ? item : Poe2Currency.RollDropRarity(item, type, mods, random, 0, reward.Rarity, reward.Rarity);
    }

    /// <summary>The other items a chest or a monster gives once. That there is one, and where, is the client's (the flag and its map
    /// pin's room). What it is: the flag's name for the first two orbs and for the weapon of G2_3; the others are from the web, Maxroll's
    /// "Campaign Walkthrough" and "Campaign Secrets" of Acts 1 to 3 (both updated for 1.0, December 2026).</summary>
    public static readonly IReadOnlyList<ItemReward> Items =
    [
        Supplies("G1_3", "Currency/CurrencyAddModToMagic"),
        Supplies("G1_4", "Currency/CurrencyUpgradeToMagic"),
        Supplies("G1_5", "Gems/SkillGemUncut2"),
        Supplies("G1_8", "SoulCores/RuneEnhanceLesser"),
        Supplies("G1_9", "Amulets/FourAmulet5"),
        Supplies("G1_12", "Gems/SupportGemUncut1"),
        Supplies("G1_13_1", "Gems/SkillGemUncut4"),
        new("G1_8", Poe2BloodBasin.Acolyte, Poe2BloodBasin.AmuletFlag, "Metadata/Items/Amulets/FourAmulet1", Rarity: ItemRarity.Magic, Recorded: true),
        // Of the area's level, not the King's.
        new("G1_5", M + "RustKing/TheRustKingBoss", "RustKingSocketedBodyArmourPickedUp", "Metadata/Items/Armours/BodyArmours/FourBodyDex2", Rarity: ItemRarity.Magic, OfArea: true, Recorded: true),
        new("G1_4", "Metadata/Terrain/Gallows/Act1/1_4/Objects/DeadMessengerChest", "G1_4DeadMessengerRewardPickedUp", "Metadata/Items/Currency/CurrencyUpgradeToMagic", Recorded: true),
        new("G1_12", C + "CarverTribeWickerBasket01Landmark", "CanopyLandmarkRewardPickedUp", "Metadata/Items/Currency/CurrencyIdentification", Recorded: true),
        new("G1_13_1", M + "Werewolves/Conquerors/WerewolfProwlerLANDMARK", "G1_13_1FrostwolfRewardPickedUp", "Metadata/Items/Rings/FourRing4", Recorded: true),
        new("G2_8", "Metadata/Terrain/Gallows/Act2/2_8/Objects/LandmarkSkeletonChest", "DesharArtificerOrbPickedUp", ArtificersOrb),
        // The Watchful Twins, Hunin and Mugin: two rares of one room.
        new("G2_8", Hunin, "BurialSpiresLandmarkSanctumKeyPickedUp", DjinnBarya, Twin: Mugin),
        new("G2_8", Mugin, "BurialSpiresLandmarkSanctumKeyPickedUp", DjinnBarya, Twin: Hunin),
        // The Magma Twins: "Lightning first: Ruby Ring, Fire first: Topaz Ring" (web, a levelling guide of Act 4), so the last one
        // gives the ring of its own element. Maxroll has "a Magic or Rare Ring": magic is ours.
        new("G4_1_2", Magmanore, "Act4RattlecageRingAcquired", "Metadata/Items/Rings/FourRing3", Rarity: ItemRarity.Magic, Twin: Sulphirox, BothDead: MagmaTwins),
        new("G4_1_2", Sulphirox, "Act4RattlecageRingAcquired", "Metadata/Items/Rings/FourRing5", Rarity: ItemRarity.Magic, Twin: Magmanore, BothDead: MagmaTwins),
        new("G3_3", "Metadata/Terrain/Gallows/Act3/3_3/Objects/Landmark_Chest", "JungleDepthsLandmarkRewardPickedUp", Classes: ["Gloves"], Rarity: ItemRarity.Rare),
        new("G3_2_1", "Metadata/Terrain/Gallows/Act3/3_2_1/Objects/Landmark_Chest", "JungleOutskirtsLandmarkRewardPickedUp", Classes: ["Boots"], Rarity: ItemRarity.Rare),
        new("G2_10_1", C + "Caravan/DreadnoughtMarakethChestQuarryLandmark", "MawdunQuarryArtificerOrbPickedUp", ArtificersOrb),
        new("G1_4", "Metadata/Terrain/Gallows/Act1/1_4/Objects/HagCauldron", "WitchCauldronLifeFlaskAcquired", "Metadata/Items/Flasks/FourFlaskLife2", With: "Metadata/Items/Flasks/FourFlaskMana2"),
        // One of the three urns: the ring of its element with the lesser rune of it.
        new("G2_4_3", Poe2QuestObjects.Offering + "Fire", "KethSanctumRingPickedUp", "Metadata/Items/Rings/FourRing3", With: "Metadata/Items/SoulCores/RuneFireLesser"),
        new("G2_4_3", Poe2QuestObjects.Offering + "Cold", "KethSanctumRingPickedUp", "Metadata/Items/Rings/FourRing4", With: "Metadata/Items/SoulCores/RuneColdLesser"),
        new("G2_4_3", Poe2QuestObjects.Offering + "Lightning", "KethSanctumRingPickedUp", "Metadata/Items/Rings/FourRing5", With: "Metadata/Items/SoulCores/RuneLightningLesser"),
        // Four bases have this name; that it is this one is inferred: the only plain one with an .it file of its own.
        new("G3_14", Poe2QuestObjects.TrialmastersGift, Poe2QuestObjects.GiftTaken, "Metadata/Items/Ultimatum/UltimatumKeyNew"),
        // Both pages: "guaranteed Iron Ring or Lazuli Ring", "a random ring". No page gives its rarity: normal is ours.
        new("G1_7", "Metadata/Terrain/Gallows/Act1/1_7/Objects/Landmark_Chest", "GraveyardSarcophagusRingPickedUp", OneOf: ["Metadata/Items/Rings/FourRing1", "Metadata/Items/Rings/FourRing2"]),
        new("G1_13_2", "Metadata/Terrain/Gallows/Act1/1_13_2/Objects/BlacksmithChest", "OghamVillageSoulCorePickedUp", "Metadata/Items/QuestItems/SoulCores/RuneBlankQuest"),
        new("G1_13_2", "Metadata/Terrain/Gallows/Act1/1_13_2/Objects/BlacksmithChest", "OghamVillageArtificerOrbPickedUp", ArtificersOrb),   // both flags recorded on the official server, 28 Dec, 1.0.1
        // The title of the place names Lim the Impaler, the flag his rare weapon; that he and not a corpse there gives it is inferred.
        new("G2_3", M + "Mutewind/MutewindWomanSpearCorrodedEliteRareName", "LimRareWeaponPickedUp", Classes: Weapons, Rarity: ItemRarity.Rare),
        new("G2_4_1", C + "BurialChamberChestLandmarkKethCity", "KethCityUndergroundChestRewardPickedUp", Classes: ["Amulet"], Rarity: ItemRarity.Magic),
        // "Guaranteed Lesser Rune"; which ones it can be is not named, so any of them, each as likely, is ours.
        new("G2_7", "Metadata/Terrain/Gallows/Act2/2_7/Objects/LandmarkSwordChest", "TitanGrottoRunePickedUp", OneOf: LesserRunes),
        new("G3_1", "Metadata/Terrain/Gallows/Act3/3_1/Objects/Landmark_Chest", "SandsweptMarshLandmarkRewardPickedUp", Classes: ["Ring"], Rarity: ItemRarity.Magic),
        new("G3_1", C + "CarverTribeWickerBasketLandmark02", "CannibalEncounterItemTaken", "Metadata/Items/Currency/CurrencyAddSkillGemSocket3"),
        new("G3_2_2", M + "VaalSavage/VaalSavageShamanLandmarkNamed", "WaterwaysLandmarkRewardPickedUp", Classes: Weapons, Rarity: ItemRarity.Rare),
        new("G3_5", "Metadata/Terrain/Gallows/Act3/3_5/Objects/Landmark_Chest", "ChimeralWetlandsLandmarkRewardPickedUp", Classes: Armour, Rarity: ItemRarity.Rare),
        new("G3_5", M + "MushroomFungus/MushroomFungusPurple", "FungulMenaceRewardRewardPickedUp", Classes: ["Amulet"], Rarity: ItemRarity.Magic),
    ];

    const string ArtificersOrb = "Metadata/Items/Currency/CurrencyAddEquipmentSocket";

    /// <summary>What a monster or a chest of an area gives once, or null.</summary>
    public static Reward? Of(string? area, string source) =>
        area is null ? null : All.FirstOrDefault(r => r.Area == area && r.Source.Equals(source, StringComparison.OrdinalIgnoreCase));
}
