using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

public static partial class Poe2FlaskRules
{
    /// <summary>
    /// The monsters' <c>monster_slain_flask_charges_granted_+%</c>, by variety: MonsterVarieties' Mods and Special_Mods of the 1.0.1 client (the called
    /// soldiers of the Executioner by GenericMinionIncreasedFlaskCharges; the bosses that fight in pairs have -50). Recorded once with it (official server,
    /// 28 Dec, 1.0.1): 18 of those soldiers gave a life flask 20 charges with the belt's own, half a charge each would be 9.
    /// Not here: the value 1 of two varieties, and what an .ot file gives instead of a mod (the summoned grubs' 250, the hatchling's -100).
    /// Whether it moves the charms' charges is not known (her charm was full): it does not here.
    /// </summary>
    static readonly IReadOnlyDictionary<string, int> Granted = new Dictionary<string, int>(
    [
        .. Of(-50, "Hags", "UrchinHagBossHagBattleMap", "UrchinHagBossHagBattleMap2", "UrchinHagBossHagBattleInterlude", "UrchinHagBossHagBattleInterludeCampaignSTANDALONE"),
        .. Of(-50, "MastodonBoss", "MastodonBoss", "MastodonBossCampaignSTANDALONE", "MastodonBossMAP", "MastodonBossSTANDALONE"),
        .. Of(-50, "BoneCultists/BoneCultist_Necromancer", "BoneCultist_NecromancerBoss", "BoneCultist_NecromancerBossCampaignSTANDALONE", "BoneCultist_NecromancerBossMAP", "BoneCultist_NecromancerBossMAPSOLO", "BoneCultist_NecromancerBossSTANDALONE"),
        .. Of(-50, "IgnagdukBogWitch", "IgnagdukBogWitchHagBattleMap", "IgnagdukBogWitchHagBattleMap2", "IgnagdukBogWitchHagBattleInterlude", "IgnagdukBogWitchHagBattleInterludeCampaignSTANDALONE"),
        .. Of(-50, "VaalMonsters/Living/BloodPriests", "VaalBloodPriestessBoss_", "VaalBloodPriestBoss_", "VaalBloodPriestessBossMAP_", "VaalBloodPriestBossMAP_", "VaalBloodPriestessBossSTANDALONE", "VaalBloodPriestBossSTANDALONE"),
        .. Of(-50, "HusbandMonster", "BloodKnightBoss", "BloodKnightBossMAP_", "BloodKnightBossMAP2_", "BloodKnightBossSTANDALONE"),
        .. Of(-50, "WifeMonster", "VampireQueenBoss", "VampireQueenBossMAP_"),
        .. Of(-50, "MudBurrower/DevourerDuo", "DevourerBossDuoHead", "DevourerBossDuoHeadMAP_"),
        .. Of(-50, "MarakethSanctumTrial/Boss/Shakari", "ShakariDuo", "ShakariDuoMAP_"),
        .. Of(-50, "Conquerors/Bosses", "BloodPriestessConquerorsBoss", "BloodPriestConquerorsBoss", "BloodPriestessConquerorsBossEndGame", "BloodPriestConquerorsBossEndGame"),
        .. Of(50, "SkeletonSoldier/Rusted", "RustedSoldierOneHandSwordBoss", "RustedSoldierOneHandSwordShieldBoss_"),
        .. Of(100, "Zombies/Lumberjack", "LumberingDrownedUnarmedHighAggroRangeMiller", "LumberingDrownedUnarmedPhysicsHighAggroRangeMiller", "LumberingDrownedOneHandAxeHighAggroRangeMiller", "LumberingDrownedOneHandAxePhysicsHighAggroRangeMiller"),
        .. Of(100, "Mercenary/Infected", "InfectedMercenaryCrossbowExecutionerMinion", "InfectedMercenaryCrossbowExecutionerMinionSTANDALONE", "InfectedMercenaryAxeShieldExecutionerMinion", "InfectedMercenaryAxeShieldExecutionerMinion_STANDALONE", "InfectedMercenaryAxeAxeExecutionerMinion", "InfectedMercenaryAxeAxeExecutionerMinionSTANDALONE"),
        .. Of(150, "Skeletons/Basic", "GraveSkeletonUnarmedHusbandWife", "GraveSkeletonOneHandSwordHusbandWife", "GraveSkeletonOneHandSwordShieldHusbandWife", "GraveSkeletonBowHusbandWife", "GraveSkeletonCasterColdHusbandWife"),
        .. Of(200, "Wolves", "RottenWolfHagSummoned", "RottenWolfHagSummonedDead"),
        .. Of(200, "CarnivorousPlantEater/OldForest", "CarnivorousPlantEaterVineOldForest"),
        .. Of(300, "Baron", "BaronWerewolfSummon", "BaronWerewolfProwlerSummon"),
        .. Of(300, "SkeletalKnight", "SkeletalKnightBossMinion"),
    ], StringComparer.OrdinalIgnoreCase);

    static IEnumerable<KeyValuePair<string, int>> Of(int percent, string folder, params string[] names) =>
        names.Select(n => KeyValuePair.Create($"Metadata/Monsters/{folder}/{n}", percent));

    /// <summary><c>Game_POE2_CHARGES_GRANTED=0</c>: every monster gives what its rarity gives.</summary>
    public static bool ChargesGranted { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CHARGES_GRANTED") != "0";

    /// <summary>The charges the kill of this monster gives each flask before the player's modifiers.</summary>
    public static double FlaskChargesOfKill(MonsterRarity rarity, string? variety) =>
        FlaskChargesOnKill(rarity) * (100 + (ChargesGranted && variety is not null ? Granted.GetValueOrDefault(variety) : 0)) / 100.0;
}
