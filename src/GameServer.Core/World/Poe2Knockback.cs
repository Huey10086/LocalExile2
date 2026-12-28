namespace GameServer.Core.World;

/// <summary>
/// How far a hit knocks its target back (client build 27491293, 0x14222f400, called from the hit handler 0x14221c060 for a
/// hit with flag 0x800): base_knockback_distance / 100 cells, 4 without that stat, times 1 + the hit's distance percent,
/// times KnockbackMomentumSizeFactorNumerator / (KnockbackMomentumSizeFactorDenominator + s²) with s = the target's
/// pushiness / 10 (the byte that the client copies from MonsterVarieties at 0x1421f6857, pushiness: 50 for ViperLegionnaireShield_). It moves there at
/// distance × 0.25 × 37.5 cells a second. The client looks for base_knockback_distance in the skill's record, which does not have it: the server
/// puts a skill's own distance into the hit's percent, of these 4 cells (measured 2026-12-27: Wind Serpent's Fury's 15 and 5 were 4 and 4).
/// </summary>
public static class Poe2Knockback
{
    /// <summary>GameConstants KnockbackMomentumSizeFactorNumerator and Denominator, and the client's distance in cells.</summary>
    public const double SizeNumerator = 22, SizeDenominator = 14, BaseCells = 4;

    /// <summary>The seconds the push lasts: 1 / (0.25 × 37.5).</summary>
    public const double Seconds = 1 / (0.25 * 37.5);

    public static double Cells(int percent, int pushiness = 0, double cells = BaseCells)
    {
        int size = pushiness / 10;
        return cells * Math.Max(0, 1 + percent / 100.0) * SizeNumerator / (SizeDenominator + size * size);
    }

    /// <summary>The cells a hit with this angle byte pushes its target by, before walls and bodies: (0, -20) turned by the angle
    /// (byte / 255 of a turn), rounded to whole numbers, scaled to <see cref="Cells"/> and rounded again (0x14222f4f0,
    /// 0x142599530, 0x1401d6700). The push then goes along a Bresenham line to the last cell before one whose walk value is
    /// not above the target's object size (0x1420fa710, 0x14218ba40), back to where no body is in the way that cannot be shoved aside (0x1420f99d0, <see cref="Poe2Shove"/>),
    /// and lasts as much shorter as it is cut.</summary>
    public static (int X, int Y) Offset(byte angle, int percent, int pushiness = 0)
    {
        double turn = angle / 255.0 * Math.Tau;
        double x = Math.Floor(20 * Math.Sin(turn) + 0.5), y = Math.Floor(-20 * Math.Cos(turn) + 0.5);
        double scale = Cells(percent, pushiness) / Math.Sqrt(x * x + y * y);
        return ((int)Math.Floor(x * scale + 0.5), (int)Math.Floor(y * scale + 0.5));
    }

    /// <summary>The skills of monsters and bosses whose hits knock back and by which distance percent (GrantedEffects Id; GrantedEffectStatSets of
    /// its main set: global_knockback or a base_knockback_distance, without cannot_knockback; knockback_distance_+%, a distance of its own as a share
    /// of the 4 cells). Not in it: skills whose distance falls off with the range (generic_knockback_distance_limit: some exiles' and the bear
    /// companion's), and further sets (Viper Napuatzi's MeleeAtAnimationSpeedHookThrowKnockback).</summary>
    public static readonly IReadOnlyDictionary<string, short> MonsterSkills = new Dictionary<string, short>
    {
        ["ArmourBreakerRogueExileWarrior2"] = 0, ["BurdenedWretchSlamCloseRange"] = 200, ["BurstShotArmourPiercingBoltMonster"] = -75,
        ["BurstShotIncendiaryBoltMonster"] = -81, ["CompanionBearSlam"] = 0, ["CompanionBearWarcry"] = 0,
        ["CrowbellBellChargeTriggerGA"] = 0, ["CrowbellMeleeComboEnraged"] = 0, ["CrowbellMeleeSlashEnraged"] = 0,
        ["CrowbellMeleeSwipeEnraged"] = 0, ["CrowbellUltimateGA"] = 0, ["DeliriumDemonMeleeLeft"] = 0,
        ["DeliriumDemonMeleeRight"] = 0, ["ExplosiveShotRogueExileMercenary1"] = 0, ["FragmentationRoundsRogueExileMercenary1"] = -75,
        ["GABaronWolfBloodBurst"] = 20, ["GABaronWolfDashDangerRectangle"] = 20, ["GABogSavageStalkerSpinAttack"] = 25,
        ["GADeliriumDemonSlashLeftTriggered"] = 0, ["GADeliriumDemonSlashRightTriggered"] = 0, ["GADeliriumDemonTeleportAttackTriggeredCone"] = 0,
        ["GADeliriumDemonTeleportAttackTriggeredCone2"] = 0, ["GAMarakethSentinalMaceBossMarkerSlamImpact"] = 0, ["GAMarakethSentinelUnarmedBossFistSlam"] = 0,
        ["GAMarakethSentinelUnarmedBossFistSlamFrontalCone"] = 0, ["GAMarakethSentinelUnarmedBossFootSlamWave"] = 0, ["GAMarakethSentinelUnarmedBossFootSlamWaveLeft"] = 0,
        ["GAMarakethSentinelUnarmedBossFootSlamWaveRight"] = 0, ["GAMidwifeBossBellyKnockback"] = 10, ["GAMudBurrowerDivePush"] = 20,
        ["GARathbreakerChargeSlash"] = 0, ["GASkeletonSnakeBossHeadSlam"] = 600, ["GASkeletonSnakeBossHeadSlam180"] = 600,
        ["GAVaalSentinelUnarmedBossFootSlamWave"] = 0, ["GPSPaleWalkerWave"] = 175, ["HusbandMonsterCleave"] = 0,
        ["HusbandMonsterCleaveEmpowered"] = 0, ["HusbandMonsterComboAttack"] = 0, ["MeleeAtAnimationSpeedUniqueWithDirectionalKnockback"] = 100,
        ["MudBurrowerGoopTriggerKnockbackGA"] = 0, ["MudBurrowerTailSweepAcidGA"] = 200, ["MudBurrowerTailSweepGA"] = 200,
        ["PlasmaBlastRogueExileMercenary2"] = 0, ["RapidShotIncendiaryBoltMonster"] = -92, ["RapidShotRogueExileMercenary1"] = -92,
        ["RathbreakerCharge"] = 0, ["SeismicCryRogueExileWarrior2"] = 0, ["SwollenMillerBodySlamTriggerGA"] = -25,
        ["SwollenMillerChargeTrample"] = 0, ["SwollenMillerMeleeCombo2"] = 50, ["SwollenMillerMeleeTrampleCombo"] = 50,
        ["TCBaronBossHumanImpale"] = 0, ["TCGladiatorPitbull"] = 0, ["TCIceGoblinCharge"] = 0,
        ["TCRathbreakerDrivebyCharge"] = 0, ["TCTwilghtOrderSoldierCharge"] = 0, ["WifeMonsterComboAttack"] = 0,
        ["WindSerpentsFuryRogueExileHuntress1"] = 275,
    };

    /// <summary>The MonsterVarieties whose Mods carry cannot_be_knocked_back.</summary>
    public static readonly IReadOnlySet<string> Immune = new HashSet<string>
    {
        "Metadata/Monsters/Breach/NPC/ChayulaFarmerWild",
        "Metadata/Monsters/Breach/NPC/ChayulaFarmerWildFirstBossEncounter",
        "Metadata/Monsters/Breach/NPC/ChayulaFarmerWildFirstEncounter",
        "Metadata/Monsters/Breach/NPC/ChayulaFarmerWildFollow",
        "Metadata/Monsters/Breach/NPC/ChayulaFarmerWildFollowFirstHive",
        "Metadata/Monsters/CyclopsSpiderBoss/CyclopsSpiderBoss",
        "Metadata/Monsters/DoryaniMechSuit/DoryaniMech",
        "Metadata/Monsters/DoryaniMechSuit/DoryaniMechMap",
        "Metadata/Monsters/DoryaniMechSuit/DoryaniMechStandalone_",
        "Metadata/Monsters/DoryaniMechSuit/DoryaniMechStandalone_Invasion",
        "Metadata/Monsters/GiantStarfish/GiantStarfish_",
        "Metadata/Monsters/LeagueIncursionNew/Golemworks/DoryaniMechMiniIncursion",
        "Metadata/Monsters/LeagueRitual/DemonFaction/DemonBurrower",
        "Metadata/Monsters/LeagueRitual/DemonFaction/DemonBurrowerWILDWOOD",
        "Metadata/Monsters/Mtx/BrambleBash/BrambleBurrower",
        "Metadata/Monsters/MudBurrower/BrambleBurrower",
        "Metadata/Monsters/MudBurrower/MudBurrowerHeadBoss",
        "Metadata/Monsters/MudBurrower/MudBurrowerHeadBossCampaignSTANDALONE_",
        "Metadata/Monsters/MudBurrower/MudBurrowerHeadBossMAP2__",
        "Metadata/Monsters/MudBurrower/MudBurrowerHeadBossMAP_",
        "Metadata/Monsters/MudBurrower/MudBurrowerHeadBossMAP_clone_",
        "Metadata/Monsters/MudBurrower/MudBurrowerHeadBossMinion1",
        "Metadata/Monsters/MudBurrower/MudBurrowerHeadBossMinion2",
        "Metadata/Monsters/MudBurrower/MudBurrowerHeadBossSTANDALONE",
        "Metadata/Monsters/MudBurrower/MudBurrowerHeadTrap",
        "Metadata/Monsters/MudBurrower/MudBurrowerHeadTrap2",
        "Metadata/Monsters/MudBurrower/MudBurrowerTailBoss_",
        "Metadata/Monsters/MudBurrower/SpiresBurrower",
        "Metadata/Monsters/MudBurrower/SpiresBurrowerSanctumTrial",
        "Metadata/Monsters/RatKing/RatKing",
        "Metadata/Monsters/RatKing/RatKingMAP_",
        "Metadata/Monsters/RootedGuys/RootedGuy05/RootedBarrier",
        "Metadata/Monsters/TheBeast/Phase1/TheBeastPhase1",
        "Metadata/Monsters/Totems/MonsterTotemArchnemesisObelisk",
        "Metadata/Monsters/TumourMonsters/Statue06/TumourStatue6",
        "Metadata/Monsters/TumourMonsters/Statue07/TumourStatue7_",
        "Metadata/Monsters/VaalForgeMaster/VaalForgemaster",
        "Metadata/Monsters/VaalForgeMaster/VaalForgemasterMAP",
    };
}
