using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Act 5 bosses (PORTING-POE2.md, wave 78): the second stage of Lumerius, Nero, Ursea and Thrax and the parts of
/// Caelus, the Vermin Lord, Paulius, Phanos, the Profane Colossus, Odyg, Armando, Siro and Magnus, on hand-made records with their skills' real ids and
/// keys, and on their map copies when data/poe2 is there.</summary>
public class BossesAct5Poe2Tests
{
    const string Lumerius = "Metadata/Monsters/Domerius/LumeriusBoss";
    const string Nero = "Metadata/Monsters/TwilightOrderHighPriest/TwilightOrderHighPriestBoss";
    const string Ursea = "Metadata/Monsters/MidWifeandBaby/Midwife/MidwifeBoss";
    const string Thrax = "Metadata/Monsters/CyclopsMiniBoss/CyclopsBoss_";

    static readonly Poe2Monsters.LevelStats Level2 = new(2, 20, 10, 10, 0, 0, 0);

    static Poe2BossesLate.Boss Boss(string id, params (string Effect, string Active, string? Animation, int CooldownMs)[] skills) =>
        new(id, 1, id, [new("G5_1", "Act 5", 60, "act5")], DamageMultiplier: 100, AttackDistance: [0, 6],
            Skills: [.. skills.Select(s => new Poe2BossesLate.Skill(s.Effect, 1, s.Active, s.Animation, "clip", 2000, 900, s.CooldownMs,
                s.CooldownMs > 0 ? 1 : 0, [new Poe2BossesLate.StatSet(s.Effect, 1, 0,
                    s.Active == "geometry_spell" ? new() { ["fire"] = [0.8, 1.2] } : null)]))]);

    static readonly Poe2BossesLate.Boss LumeriusRecord = Boss(Lumerius,
        ("MeleeAtAnimationSpeedBoss", "melee", null, 0),
        ("MAASLumeriusBossBackSwingLeft", "melee", "BossAttack7", 0),
        ("EAALumeriusBossInwardsDonutSlam", "empty_action_attack", "BossAttack1", 17000),
        ("EASLumeriusBossDescryCannonLaunch", "empty_action_spell", "BossAttack2", 27000),
        ("EAALumeriusBossHolyBoltCascade", "empty_action_attack", "BossAttack3", 23000),
        ("EAALumeriusBossDunkSlam", "empty_action_attack", "BossAttack6", 11500),
        ("EAALumeriusBossAntiGravProjLaunch", "empty_action_attack", "BossAttack4", 20000),
        ("EASLumeriusBossCommandArtillery", "empty_action_spell", "BossBuff1", 23000),
        ("CTS3LumeriusBossSwapToPhase2", "change_to_stance3", null, 0),
        ("MAASLumeriusBossP2", "melee", "Melee", 0),
        ("EAALumeriusBossP2HoverSlam", "empty_action_attack", "BossAttack2", 9000),
        ("CTS4LumeriusBossP2FireDonutOfDestruction", "change_to_stance4", "ChangeToStance4", 45000),
        ("GALumeriusBossInwardDonut1", "geometry_attack", null, 0),
        ("EDSLumeriusBossDescryCannonShot", "effect_driven_spell", "SpellAreaOfEffect", 0),
        ("MPSLumeriusBossAntiGravProj", "monster_projectile_spell", "SpellProjectile", 0),
        ("GALumeriusBossP2HoverSlamStompImpact", "geometry_attack", null, 0),
        ("GALumeriusBossP2HoverSlamDescryImpact", "geometry_attack", null, 0));

    static IEnumerable<string> Picks(Poe2BossesLate.Boss b, int phase) => Poe2BossesLate.Plan(b).Phases[phase].Moves.Select(m => m.Effect);

    [Fact]
    public void Lumerius_fights_on_with_his_second_form_s_moves_when_his_life_runs_out()
    {
        var plan = Poe2BossesLate.Plan(LumeriusRecord);
        Assert.Equal([1.0, 0.0], plan.Phases.Select(p => p.EnterBelow));
        Assert.Equal(["MeleeAtAnimationSpeedBoss", "MAASLumeriusBossBackSwingLeft", "EAALumeriusBossInwardsDonutSlam",
            "EASLumeriusBossDescryCannonLaunch", "EAALumeriusBossHolyBoltCascade", "EAALumeriusBossDunkSlam",
            "EAALumeriusBossAntiGravProjLaunch", "EASLumeriusBossCommandArtillery"], Picks(LumeriusRecord, 0));
        Assert.Equal(["MeleeAtAnimationSpeedBoss", "MAASLumeriusBossP2", "EAALumeriusBossP2HoverSlam"], Picks(LumeriusRecord, 1));
        var moves = Poe2BossesLate.Moves(LumeriusRecord);
        Assert.Equal("GALumeriusBossInwardDonut1",
            Poe2BossesLate.TriggeredBy(moves.Single(m => m.Effect == "EAALumeriusBossInwardsDonutSlam"), moves)?.Effect);
        Assert.Equal("GALumeriusBossP2HoverSlamDescryImpact",
            Poe2BossesLate.TriggeredBy(moves.Single(m => m.Effect == "EAALumeriusBossP2HoverSlam"), moves)?.Effect);
    }

    [Fact]
    public void Nero_changes_his_runes_and_lasers_for_the_demon_s()
    {
        var nero = Boss(Nero, ("MeleeAtAnimationSpeedUnique", "melee", null, 0),
            ("EASTwilightOrderHighPriestRuneTeleport", "empty_action_spell", "SpellAreaOfEffectCold", 4000),
            ("EASTwilightOrderHighPriestLasers", "empty_action_spell", "SpellProjectileFire", 22000),
            ("EASTwilightOrderHighPriestGetDemonPowers", "empty_action_spell", "SpellProjectileCold", 0),
            ("EDSTwilightOrderHighPriestPizzaStrike", "effect_driven_spell", "SpellAreaOfEffect", 0),
            ("MPSTwilightOrderHighPriestDemonProj", "monster_projectile_spell", "SpellProjectileChaos", 0),
            ("MPSTwilightOrderHighPriestHolyProj", "monster_projectile_spell", "SpellProjectileLightning", 0),
            ("EASTwilightOrderHighPriestRuneDemonTeleport", "empty_action_spell", "SpellAreaOfEffectCold", 2000),
            ("EASTwilightOrderHighPriestDemonLasers", "empty_action_spell", "SpellProjectileUpwardChaos", 22000),
            ("GAHighPriestLasersStaffSlam", "geometry_attack", "HeavyStrike", 0),
            ("GAHighPriestLasersStaffSlamCorrupted", "geometry_attack", "HeavyStrike", 0));
        Assert.Equal(["MeleeAtAnimationSpeedUnique", "EASTwilightOrderHighPriestRuneTeleport", "EASTwilightOrderHighPriestLasers",
            "MPSTwilightOrderHighPriestHolyProj"], Picks(nero, 0));
        Assert.Equal(["MeleeAtAnimationSpeedUnique", "MPSTwilightOrderHighPriestDemonProj", "EASTwilightOrderHighPriestRuneDemonTeleport",
            "EASTwilightOrderHighPriestDemonLasers"], Picks(nero, 1));
        // A teleport hits nothing; the words of his name alone would give it the lasers' slam.
        var moves = Poe2BossesLate.Moves(nero);
        Poe2BossesLate.Move? Part(string effect) => Poe2BossesLate.TriggeredBy(moves.Single(m => m.Effect == effect), moves);
        Assert.Null(Part("EASTwilightOrderHighPriestRuneTeleport"));
        Assert.Equal("GAHighPriestLasersStaffSlam", Part("EASTwilightOrderHighPriestLasers")?.Effect);
        Assert.Equal("GAHighPriestLasersStaffSlamCorrupted", Part("EASTwilightOrderHighPriestDemonLasers")?.Effect);
    }

    [Fact]
    public void Ursea_and_Thrax_change_their_weapons_moves()
    {
        var ursea = Boss(Ursea, ("MeleeAtAnimationSpeedBoss", "melee", null, 0), ("MeleeAtAnimationSpeedComboTEMP", "melee", "MeleeCombo", 0),
            ("EASMidwifeSummonBabies1", "empty_action_spell", "SummonMinion", 20000),
            ("EASMidwifeSummonBabies2", "empty_action_spell", "SummonMinionLightning", 20000),
            ("MAAMidwifeBossScissorCombo1", "melee", "SpellAreaOfEffectFire", 8000),
            ("EAAMidwifeBossDualWieldCombo1", "empty_action_attack", "SpellAreaOfEffectFire", 16000),
            ("CTS3MidwifeBoss", "change_to_stance3", null, 0));
        Assert.Equal(["MeleeAtAnimationSpeedBoss", "EASMidwifeSummonBabies1", "MAAMidwifeBossScissorCombo1"], Picks(ursea, 0));
        Assert.Equal(["MeleeAtAnimationSpeedBoss", "MeleeAtAnimationSpeedComboTEMP", "EASMidwifeSummonBabies2", "EAAMidwifeBossDualWieldCombo1"],
            Picks(ursea, 1));

        var thrax = Boss(Thrax, ("MeleeAtAnimationSpeedUnique", "melee", null, 0),
            ("EASCyclopsBossBallThrow", "empty_action_spell", "SpellProjectile", 15000),
            ("GACyclopsBossThrowSlam", "geometry_attack", "GroundSlamOffhand", 15000),
            ("GACyclopsBossComboEndClose", "geometry_attack", "GroundSlam", 0),
            ("CyclopsBossMeleeL180", "melee", "MeleeFire", 0), ("CyclopsBossMeleeL180Fire", "melee", "MeleeFireCombo", 0),
            ("CyclopsBossMeleeFire", "melee", "Cleave", 0), ("MASExtraAttackDistance20", "melee", "GroundSlam", 0),
            ("CyclopsBossMeleeFireDistance20", "melee", "MeleeLightning", 0),
            ("GACyclopsBossThrowFireSlam", "geometry_attack", "GroundSlamOffhand", 15000),
            ("EASCyclopsBossBallThrowFire", "empty_action_spell", "SpellProjectileFire", 15000));
        Assert.Equal(["MeleeAtAnimationSpeedUnique", "EASCyclopsBossBallThrow", "GACyclopsBossThrowSlam", "CyclopsBossMeleeL180",
            "MASExtraAttackDistance20"], Picks(thrax, 0));
        // No plain swing once the ball burns: the fire variants of both take their place.
        Assert.Equal(["CyclopsBossMeleeL180Fire", "CyclopsBossMeleeFire", "CyclopsBossMeleeFireDistance20", "GACyclopsBossThrowFireSlam",
            "EASCyclopsBossBallThrowFire"], Picks(thrax, 1));
    }

    // The moves a boss of one stage picks, each with the hit it fires: "" for none, "own" for one that deals its own.
    static IEnumerable<string> Fires(Poe2BossesLate.Boss b)
    {
        var all = Poe2BossesLate.Moves(b);
        return Poe2BossesLate.Plan(b).Phases.Single().Moves.Select(m => $"{m.Effect} > " + (m.IsSpell || m.Kind
            is Poe2BossesLate.MoveKind.Melee or Poe2BossesLate.MoveKind.AreaAttack or Poe2BossesLate.MoveKind.Projectile
            ? "own" : Poe2BossesLate.TriggeredBy(m, all)?.Effect));
    }

    [Fact]
    public void Caelus_hits_with_what_his_own_skills_have()
    {
        const string k = "ImperialGraveyardKnight";
        Assert.Equal(["MeleeAtAnimationSpeedUnique > own", $"EAS{k}FireSwordSlam > GA{k}FireSwordSlam1", $"MD{k}TrackingSword > ",
            $"EAS{k}LightningSwordCleave > GA{k}LightningSwordCleave", $"EAS{k}PhysSwordFlicker > ", $"EAS{k}FireSwordDegen > ",
            $"EAS{k}MinionSwordSummon > GA{k}MinionSwordThrust"],
            Fires(Boss($"Metadata/Monsters/{k}/{k}", ("MeleeAtAnimationSpeedUnique", "melee", null, 0),
                ($"EAS{k}FireSwordSlam", "empty_action_spell", "SpellProjectileFire", 20000),
                ($"MD{k}TrackingSword", "move_daemon", "SpellProjectileCold", 20000),
                ($"EAS{k}LightningSwordCleave", "empty_action_spell", "SpellProjectileLightning", 20000),
                ($"EAS{k}PhysSwordFlicker", "empty_action_spell", "SpellAreaOfEffectFire", 20000),
                ($"EAS{k}FireSwordDegen", "empty_action_spell", "SpellAreaOfEffectLightning", 20000),
                ($"EAS{k}MinionSwordSummon", "empty_action_spell", "SpellAreaOfEffectChaos", 20000),
                ($"EAS{k}RecallSwords", "empty_action_spell", "SpellAreaOfEffect", 5000),
                ($"GA{k}FireSwordSlam1", "geometry_attack", null, 0), ($"GA{k}FireSwordSlam2", "geometry_attack", null, 0),
                ($"GA{k}LightningSwordCleave", "geometry_attack", null, 0), ($"GA{k}MinionSwordThrust", "geometry_attack", null, 0))));
    }

    [Fact]
    public void The_Vermin_Lord_rolls_and_vomits_once_not_with_each_part()
    {
        Assert.Equal(["MAASRatKingMeleeCentre > own", "EAARatKingSlamForward > GARatKingSlamForward",
            "EAARatKingRollingSlam > GARatKingRollingSlam", "EASRatKingVomitBall > GSRatKingVomitBallPop"],
            Fires(Boss("Metadata/Monsters/RatKing/RatKing", ("MAASRatKingMeleeCentre", "melee", "BossAttack1", 0),
                ("EAARatKingSlamForward", "empty_action_attack", "SpellAreaOfEffectFire", 15000),
                ("EAARatKingRollingSlam", "empty_action_attack", "GroundSlam", 15000),
                ("EASRatKingVomitBall", "empty_action_spell", "SpellProjectileFire", 20000),
                ("EASLeftTurn90", "empty_action_spell", "SpellNovaFire", 0),
                ("GARatKingTurnSlam", "geometry_attack", null, 0), ("GARatKingRollingSlam", "geometry_attack", "GroundSlam", 0),
                ("GARatKingSlamForward", "geometry_attack", null, 0), ("MDRatKingVomit", "move_daemon", "SpellProjectileFire", 0),
                ("GSRatKingVomitBallPop", "geometry_spell", null, 0))));
    }

    [Fact]
    public void Paulius_does_not_strike_the_whole_arena_while_there_is_no_shield_to_hide_behind()
    {
        Assert.Equal(["MeleeAtAnimationSpeedUnique > own", "GAPauliusGigaSlam > own", "EAAPauliusShieldBash > GAPauliusShieldSlamBarrierDamage",
            "EASPauliusEssieTantrum > ", "EASPauliusStolenShield > ", "EASPauliusLeapSlam > GAPauliusLeapSlam"],
            Fires(Boss("Metadata/Monsters/EssiePaulius/EssiePaulius_Paulius", ("MeleeAtAnimationSpeedUnique", "melee", null, 0),
                ("GAPauliusGigaSlam", "geometry_attack", "GroundSlam", 8000),
                ("EAAPauliusMaceOfTheGods", "empty_action_attack", "BossAttack2", 30000),
                ("GAPauliusMaceOfTheGods", "geometry_attack", "BossAttack2", 0),
                ("EAAPauliusShieldBash", "empty_action_attack", "BossAttack3", 8000),
                ("EASPauliusEssieTantrum", "empty_action_spell", "BossSpell1", 25000),
                ("EASPauliusStolenShield", "empty_action_spell", "BossAttack4", 12000),
                ("EASPauliusCatchShield", "empty_action_spell", "BossAttack5", 0),
                ("GAPauliusShieldSlamBarrierDamage", "geometry_attack", null, 0),
                ("EASPauliusLeapSlam", "empty_action_spell", "BossMovement1", 8000),
                ("GAPauliusLeapSlam", "geometry_attack", null, 0), ("GAPauliusLeapSlam2", "geometry_attack", null, 0))));
    }

    [Theory]
    [InlineData("GACyclopsBossThrowFireSlam", "geometry_attack", false)]
    [InlineData("YamaSoulrend", "monster_soulrend", true)]
    public void An_attack_that_leaves_burning_ground_deals_its_own_hit(string effect, string active, bool spell)
    {
        var boss = Boss(Thrax) with { Skills = [new(effect, 1, active, "GroundSlamOffhand", "clip", 2000, 900, 15000, 1,
            [new Poe2BossesLate.StatSet(effect, 1, 0, DotPerMinute: new() { ["fire"] = 1 }, MoreDamagePermyriad: 6500)])] };
        var move = Poe2BossesLate.Moves(boss).Single();
        Assert.Equal(spell, move.IsSpell);
        var made = InstanceSessionPoe2.LateMove(boss, move, [move], [Level2, Level2])!;
        Assert.Equal(spell ? (BossShape.Custom, 1.0) : (BossShape.Circle, 1.65), (made.Shape, made.DamageMore!.Value));
    }

    [Fact]
    public void Phanos_dodges_without_a_hit_and_only_his_divine_orb_has_one()
    {
        Assert.Equal(["MeleeAtAnimationSpeedUnique > own", "EAAFallenGodLacerate > GAFallenGodLacerateLeft",
            "MDFallenGodBossFireBeam > GSFallenGodBossFireBeamDamage", "EASFallenGodChaosBeam > ", "EASFallenGodExaltBeam > ",
            "EASFallenGodDivineBeam > GSFallenGodDivineProjImpact", "FallenGodBossDodgeFwd > ", "FallenGodBossDodgeLeft > "],
            Fires(Boss("Metadata/Monsters/FallenGodMiniboss/FallenGodMiniboss_", ("MeleeAtAnimationSpeedUnique", "melee", null, 0),
                ("EAAFallenGodLacerate", "empty_action_attack", "BossAttack1", 20000),
                ("MDFallenGodBossFireBeam", "move_daemon", "SpellAreaOfEffect", 15000),
                ("EASFallenGodChaosBeam", "empty_action_spell", "SpellProjectileFire", 7000),
                ("EASFallenGodExaltBeam", "empty_action_spell", "SpellProjectileCold", 7000),
                ("EASFallenGodDivineBeam", "empty_action_spell", "SpellProjectileLightning", 18000),
                ("FallenGodBossDodgeFwd", "monster_dodge", "DodgeForward", 1500),
                ("FallenGodBossDodgeLeft", "monster_dodge", "DodgeLeft", 1500),
                ("GAFallenGodLacerateLeft", "geometry_attack", null, 0), ("GAFallenGodLacerateRight", "geometry_attack", null, 0),
                ("GSFallenGodBossFireBeamDamage", "geometry_spell", null, 0), ("GSFallenGodDivineProjImpact", "geometry_spell", null, 0),
                ("GSFallenGodBossBeamSlam", "geometry_spell", null, 0))));
    }

    [Theory]
    [InlineData("MAP_", "map")]
    [InlineData("STANDALONE", null)]
    public void Phanos_s_copies_swing_too(string copy, string? kind)
    {
        Assert.Equal(["MeleeAtAnimationSpeedUnique > own", "EASFallenGodDivineBeam > GSFallenGodDivineProjImpact"],
            Fires(Boss("Metadata/Monsters/FallenGodMiniboss/FallenGodMiniboss" + copy, ("MeleeAtAnimationSpeedUnique", "melee", null, 0),
                ("EASFallenGodDivineBeam", "empty_action_spell", "SpellProjectileLightning", 18000),
                ("GSFallenGodDivineProjImpact", "geometry_spell", null, 0)) with { Areas = kind is null ? [] : [new("MapCrossing", "Crossing", 65, kind)] }));
    }

    [Fact]
    public void Phanos_s_third_variety_has_the_divine_orb_s_hit_under_another_name()
    {
        var moves = Poe2BossesLate.Moves(Boss("Metadata/Monsters/FallenGodMiniboss/FallenGodMinibossSanctified",
            ("EASFallenGodDivineBeam", "empty_action_spell", "SpellProjectileLightning", 18000),
            ("GSFallenGodDivineProjImpactSanctified", "geometry_spell", null, 0), ("GSFallenGodBossBeamSlamSanctified", "geometry_spell", null, 0)));
        Assert.Equal("GSFallenGodDivineProjImpactSanctified", Poe2BossesLate.TriggeredBy(moves[0], moves)?.Effect);
    }

    [Fact]
    public void The_Profane_Colossus_leaves_the_slam_to_its_goo_monsters()
    {
        Assert.Equal(["MeleeAtAnimationSpeedUnique > own", "EAAFountainStatueBossCombo > GAFountainStatueBossComboHit1",
            "GAFountainStatueBossSlam > own", "EASFountainStatueBossGoopEruption > ",
            "EASFountainStatueBossSkullBarrage > MMSFountainStatueBossSkullBarrage"],
            Fires(Boss("Metadata/Monsters/MinibossFountainStatueMess/FountainStatueBoss", ("MeleeAtAnimationSpeedUnique", "melee", null, 0),
                ("EAAFountainStatueBossCombo", "empty_action_attack", "SpellAreaOfEffectCold", 15000),
                ("GAFountainStatueBossSlam", "geometry_attack", "GroundSlam", 20000),
                ("EASFountainStatueBossGoopEruption", "empty_action_spell", "SpellAreaOfEffectFire", 19000),
                ("EASFountainStatueBossSkullBarrage", "empty_action_spell", "SpellAreaOfEffect", 10000),
                ("GAFountainStatueBossComboHit1", "geometry_attack", null, 0), ("GAFountainStatueBossComboHit2", "geometry_attack", null, 0),
                ("MMSFountainStatueBossSkullBarrage", "monster_mortar", null, 0),
                ("EDAFountainStatueBossGooMonsterSlam", "effect_driven_attack", "SpellAreaOfEffectChaos", 0))));
    }

    [Fact]
    public void Odyg_stomps_where_his_flame_wall_starts_and_bashes_at_the_end_of_his_charge()
    {
        Assert.Equal(["MeleeAtAnimationSpeedUnique > own", "EDAHarborBossShieldCrush > own", "GAHarborBossFlailSlam > own",
            "EASHarborBossDivineShield > GSHarborBossShieldFlamethrower", "EASHarborBossFlamewall > GAHarborBossFlamewallStomp",
            "TCHarborBossCharge > GAHarborBossChargeBash"],
            Fires(Boss("Metadata/Monsters/TwilightOrder/TwilightOrderHarbourGuard/HarbourGuardBoss", ("MeleeAtAnimationSpeedUnique", "melee", null, 0),
                ("EDAHarborBossShieldCrush", "effect_driven_attack", "ShieldBash", 12000),
                ("GAHarborBossFlailSlam", "geometry_attack", "HeavyStrike", 20000),
                ("EASHarborBossDivineShield", "empty_action_spell", "SpellAreaOfEffectFire", 40000),
                ("EASHarborBossFlamewall", "empty_action_spell", "SpellAreaOfEffectCold", 22500),
                ("TCHarborBossCharge", "table_charge", "ChargeStart", 22500),
                ("EASHarborBossInterruptSlam", "empty_action_spell", "SpellAreaOfEffectLightning", 0),
                ("GSHarborBossShieldFlamethrower", "geometry_spell", null, 0), ("EDSHarborBossFlamewall", "effect_driven_spell", "SpellAreaOfEffect", 0),
                ("GAHarborBossFlamewallStomp", "geometry_attack", null, 0), ("GAHarborBossChargeStomp", "geometry_attack", null, 0),
                ("GAHarborBossChargeBash", "geometry_attack", null, 0))));
    }

    const string Armando = "Metadata/Monsters/DwarvenPipeCaster/DwarvenPipeBoss";

    [Fact]
    public void Armando_lights_his_smoke_and_leaves_the_spotlight_out()
    {
        const string k = "DwarvenPipeBoss";
        Assert.Equal(["MeleeAtAnimationSpeedUnique > own", $"EAS{k}Forward > GS{k}SmokeExplosion", $"EAS{k}Left > GS{k}SmokeExplosion",
            $"EAS{k}Right > GS{k}SmokeExplosion", $"EAS{k}RadialSmoke > GS{k}RadialSmokeExplosion", $"EAS{k}BigSmokeCloud > GA{k}UpwardProjImpact",
            $"EAS{k}SummonMinions > ", $"EAS{k}SummonSmokeClones > ", $"GS{k}FlamePoint > own"],
            Fires(Boss(Armando, ("MeleeAtAnimationSpeedUnique", "melee", null, 0),
                ($"EAS{k}Forward", "empty_action_spell", "SpellProjectileFire", 5000), ($"EAS{k}Left", "empty_action_spell", "SpellProjectileCold", 5000),
                ($"EAS{k}Right", "empty_action_spell", "SpellProjectileLightning", 5000),
                ($"EAS{k}RadialSmoke", "empty_action_spell", "SpellProjectileChaos", 5000),
                ($"EAS{k}BigSmokeCloud", "empty_action_spell", "SpellAreaOfEffect", 15000), ($"EAS{k}SpotLight", "empty_action_spell", "BossSpell1", 25000),
                ($"EAS{k}SummonMinions", "empty_action_spell", "SpellAreaOfEffectFire", 20000),
                ($"EAS{k}SummonSmokeClones", "empty_action_spell", "SpellAreaOfEffectLightning", 18000),
                ($"MPS{k}RadialSmoke", "monster_projectile_spell", "SpellProjectile", 0),
                ($"GS{k}SmokeExplosion", "geometry_spell", null, 0), ($"GS{k}RadialSmokeExplosion", "geometry_spell", null, 0),
                ($"MPS{k}ForwardSmoke", "monster_projectile_spell", "SpellProjectile", 0),
                ($"MPS{k}ForwardSmokeRetreat", "monster_projectile_spell", "SpellProjectileUpwardFire", 0),
                ($"TB{k}SummonSmokeBeam", "trigger_beam", "BossSpell1", 0), ($"EG{k}SummonSmoke", "execute_geal", null, 0),
                ($"GS{k}FlamePoint", "geometry_spell", "SpellAreaOfEffectCold", 5000), ($"GS{k}SpotLightSkillDamage", "geometry_spell", null, 0),
                ($"GA{k}UpwardProjImpact", "geometry_spell", null, 0))));
    }

    [Fact]
    public void Armando_s_smoke_goes_off_where_he_aims_not_round_him()
    {
        const string launch = "EASDwarvenPipeBossRadialSmoke", lit = "GSDwarvenPipeBossRadialSmokeExplosion";
        var record = Boss(Armando, (launch, "empty_action_spell", "SpellProjectileChaos", 5000), (lit, "geometry_spell", null, 0));
        var table = Poe2Bosses.Parse($$"""
            {"bosses": [{"id":"{{Armando}}","row":1911,"name":"Armando","areas":[{"area":"G5_4","level":2}],"bar":true,"lifeMultiplier":100,"damageMultiplier":100,
              "skills":[{"effect":100,"id":"MeleeAtAnimationSpeedUnique","active":"melee","castMs":1000,"levels":[[1,500,600]]},
                        {"effect":101,"id":"{{launch}}","active":"empty_action_spell","castMs":1000,"levels":[[1,510,610]]},
                        {"effect":102,"id":"{{lit}}","active":"geometry_spell","castMs":1000,"levels":[[1,520,620]],"skillId":10630,
                         "geometry":{"row":1594,"shape":1,"origin":12,"from":12,"to":4,"ahead":0,"radius":13,"width":0,"arc":0,"areaScales":true,
                                     "lengthScales":true,"sizeScales":false,"turn":0,"offset":[0,0],"expandMs":198,"stepMs":33,"sweep":1} }]}]}
            """);
        string[] states = ["boss_life_bar", "first_aggro", "dead"];
        var variety = new Poe2Monsters.Variety(Armando, 1911, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: states,
            Name: "Armando", AttackSpeed: 1500, MaximumAttackDistance: 6, MovementSpeed: 30, ObjectSize: 3, MaxAgroRange: 60,
            AttackEffect: 100, AttackLevels: [[1, 500, 600]]);
        var attack = Poe2Monsters.AttackOf(variety, Level2)!;
        var monster = new Poe2Monster(Armando, 1911, 2, new MonsterObjectPoe2(230, 200, 1000, variety.Components, SharedStates: states,
            Skills: Poe2Bosses.SkillsFor(table.Find(Armando)!, 2, attack)), variety, Level2, attack);
        // The player 30 cells away: out of a circle of 13 round him.
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [monster], random: new Random(1)) { BossTable = table };
        session.OverrideBoss(Armando, InstanceSessionPoe2.LateScript(record, [Level2, Level2]));
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        Run(session, 0, 2.5);
        Assert.InRange(session.PlayerLife, 1, 4999);
    }

    [Fact]
    public void Siro_does_not_strike_with_his_blade_s_ticks_or_his_warcry()
    {
        Assert.Equal(["MeleeAtAnimationSpeedBoss > own", "MDGemlingBossWhirlingBlade > GAWhirlingBladeTickDamage", "GemlingBossGemBlastCombo > own",
            "GPGemlingBossPorcupineNova > own", "GAGemlingBossSlipAttackLeft > own"],
            Fires(Boss("Metadata/Monsters/GemlingPetMiniboss/GemlingBoss", ("MeleeAtAnimationSpeedBoss", "melee", null, 0),
                ("GAGemlingBossEmpoweringWarcry", "geometry_attack", "Warcry", 12500),
                ("MDGemlingBossWhirlingBladeEmpowered", "move_daemon", "LeapSlam", 15000), ("MDGemlingBossWhirlingBlade", "move_daemon", "LeapSlam", 15000),
                ("GemlingBossGemBlastCombo", "melee", "ComboAttack", 23000), ("GemlingBossGemBlastComboEmpowered", "melee", "ComboAttack", 23000),
                ("GPGemlingBossPorcupineNova", "geometry_projectiles_attack", "SpellAoeEpic", 20000),
                ("GPGemlingBossPorcupineNovaEmpowered", "geometry_projectiles_attack", "SpellAoeEpic", 20000),
                ("GAGemlingBossSlipAttackLeft", "geometry_attack", "DodgeLeft", 6500),
                ("GAWhirlingBladeTickDamage", "geometry_attack", "SpellAreaOfEffect", 0), ("GAWhirlingBladeTickDamage2", "geometry_attack", "SpellAreaOfEffect", 0),
                ("GPGemlingBossWhirlingBladeEmpoweredNova", "geometry_projectiles_attack", null, 0),
                ("GAWhirlingBladeTickDamageWide", "geometry_attack", "SpellAreaOfEffect", 0))));
    }

    // What the generic fight gave him before he had a script: the charge of the table with its own cooldown, and a combo whose
    // strikes have their own shares of its damage.
    [Fact]
    public void Siro_s_script_keeps_his_charge_and_the_shares_of_his_combo()
    {
        var b = Boss("Metadata/Monsters/GemlingPetMiniboss/GemlingBoss", ("MeleeAtAnimationSpeedBoss", "melee", null, 0),
            ("TCGemlingBossBloodHunt", "table_charge", null, 17500), ("GemlingBossGemBlastCombo", "melee", "ComboAttack", 23000),
            ("TCGemlingBossBloodHuntEmpoweredCrash", "table_charge", null, 0));
        var moves = InstanceSessionPoe2.LateScript(b, [Level2, Level2]).Phases.Single().Moves;
        Assert.Equal(["MeleeAtAnimationSpeedBoss", "TCGemlingBossBloodHunt", "GemlingBossGemBlastCombo"], moves.Select(m => m.Effect));
        Assert.All(moves.Where(m => m.Shape == BossShape.Melee), m => Assert.True(m.OwnDamage));
        Assert.Equal((BossShape.Circle, 30.0, 17.5), (moves[1].Shape, moves[1].MaxCells, moves[1].CooldownSeconds));
        // The late bosses outside Act 5 are as they were.
        var map = b with { Id = "Metadata/Monsters/Test/Other", Areas = [new("MapWharf", "Wharf", 65, "map")] };
        Assert.Equal(["GemlingBossGemBlastCombo"], Picks(map, 0));
    }

    [Theory]
    [InlineData("act5")]
    [InlineData("map")]
    public void Magnus_swings_and_does_not_spin_or_perform_without_end(string kind)
    {
        const string k = "TwilightOrderTenderizer";
        Assert.Equal(["MeleeAtAnimationSpeedBoss > own", $"GA{k}GroundSlam > own", $"GA{k}Cyclone > own", $"GS{k}BellHeadbutt > own",
            $"MPS{k}Projectile > own", $"GS{k}BellToll > own"],
            Fires(Boss($"Metadata/Monsters/TwilightOrder/{k}/{k}", ("MeleeAtAnimationSpeedBoss", "melee", null, 0), ($"{k}Cleave", "melee", "Cleave", 0),
                ($"GA{k}GroundSlam", "geometry_attack", "GroundSlam", 12000), ($"GS{k}BellCascade", "geometry_spell", null, 0),
                ($"GA{k}Cyclone", "melee", "Cyclone", 12000), ($"GS{k}BellHeadbutt", "geometry_spell", "OffMelee", 10000),
                ($"MPS{k}Projectile", "monster_projectile_spell", "SpellProjectile", 8000),
                ($"GA{k}BeginPerformance", "geometry_attack", "SpellAoeEpic", 0), ($"GS{k}BellToll", "geometry_spell", "MeleeCold", 12000),
                ($"GA{k}CycloneNOCD", "melee", "Cyclone", 0)) with { Areas = [new("Area", "Area", 60, kind)] }));
    }

    [Fact]
    public void The_skills_named_by_hand_are_the_bosses_own()
    {
        var bosses = Poe2Bosses.Load(DataFile("bosses.json"));
        if (bosses.Count == 0) return;   // data/ not generated on this machine
        var known = bosses.All.SelectMany(b => b.Skills).Select(s => s.Id).ToHashSet();
        Assert.DoesNotContain(Poe2BossesLate.LeftOut.Concat(Poe2BossesLate.Triggers.Keys).Concat(Poe2BossesLate.Triggers.Values).Concat(Poe2BossesLate.AtTarget),
            id => id.Length > 0 && !known.Contains(id));
    }

    [Fact]
    public void A_late_boss_outside_Act_5_keeps_its_moves()
    {
        var b = Boss("Metadata/Monsters/Test/Other", ("MeleeAtAnimationSpeedBoss", "melee", null, 0), ("GASlam", "geometry_attack", "GroundSlam", 5000))
            with { Areas = [new("MapWharf", "Wharf", 65, "map")] };
        Assert.Equal(["GASlam"], Picks(b, 0));
    }

    // Lumerius 30 cells from the player, 1000 life, on his script; transform_01 as his .ao has it.
    static InstanceSessionPoe2 Fight() => Fight(LumeriusRecord, "CTS3LumeriusBossSwapToPhase2", "second_phase_epk",
        new(16833, new() { ["recover"] = [8376], ["end_recover"] = [11537] }));

    // A boss whose ChangeToStance3 plays the clip.
    static InstanceSessionPoe2 Fight(Poe2BossesLate.Boss record, string change, string state, Poe2AnimationClips.Clip clip)
    {
        var table = Poe2Bosses.Parse($$"""
            {"bosses": [{"id":"{{record.Id}}","row":2744,"name":"Boss","areas":[{"area":"G5_16","level":2}],"bar":true,"lifeMultiplier":100,"damageMultiplier":100,
              "skills":[{"effect":100,"id":"MeleeAtAnimationSpeedBoss","active":"melee","castMs":1000,"levels":[[1,500,600]]},
                        {"effect":101,"id":"{{change}}","active":"change_to_stance3","castMs":1000,"levels":[[1,510,610]]}]}]}
            """);
        string[] states = ["boss_life_bar", "first_aggro", "dead", state];
        var variety = new Poe2Monsters.Variety(record.Id, 2744, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"], SharedStates: states,
            Name: "Boss", AttackSpeed: 1500, MaximumAttackDistance: 6, MovementSpeed: 30, ObjectSize: 3, MaxAgroRange: 60,
            AttackEffect: 100, AttackLevels: [[1, 500, 600]]);
        var attack = Poe2Monsters.AttackOf(variety, Level2)!;
        const string ao = "Metadata/Monsters/Test/Boss.ao";
        var clips = new Poe2AnimationClips(
            new Dictionary<string, Poe2AnimationClips.Variety>
            {
                [record.Id] = new([ao], false, true, new Dictionary<string, Poe2AnimationClips.Key>
                    { ["ChangeToStance3"] = new([new Poe2AnimationClips.Entry("change_01")]) }, Stance: "stance2"),
            },
            new Dictionary<string, Poe2AnimationClips.Rig> { [ao] = new(null, new() { ["change_01"] = clip }) }, []);
        var monster = new Poe2Monster(record.Id, 2744, 2, new MonsterObjectPoe2(230, 200, 1000, variety.Components, SharedStates: states,
            Skills: Poe2Bosses.SkillsFor(table.Find(record.Id)!, 2, attack)), variety, Level2, attack);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 500000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [monster], random: new Random(1)) { BossTable = table, AnimationClips = clips };
        session.OverrideBoss(record.Id, InstanceSessionPoe2.LateScript(record, [Level2, Level2]));
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    static double Run(InstanceSessionPoe2 s, double from, double to, Func<bool>? until = null)
    {
        for (double t = from; t <= to + 1e-9; t += 0.05) { s.Tick(t); if (until?.Invoke() == true) return t; }
        return until is null ? to : double.NaN;
    }

    [Fact]
    public void Lumerius_does_not_die_with_his_first_life_and_has_it_back_at_the_clip_s_event()
    {
        var session = Fight();
        Run(session, 0, 3);
        Assert.Equal(0, session.BossPhase(0));
        _ = session.DamageMonsterQuietly(0, 100000, 3).ToList();
        Assert.Equal(1, session.MonsterLife(0));

        double change = Run(session, 3.05, 20, () => session.BossPhase(0) == 1);
        Assert.False(double.IsNaN(change));
        Run(session, change + 0.05, change + 8.2);
        _ = session.DamageMonsterQuietly(0, 100000, change + 8.2).ToList();
        Assert.Equal((1, 0), (session.MonsterLife(0), session.BossStateValue(0, "second_phase_epk") ?? 0));   // he takes none in the change
        Run(session, change + 8.25, change + 8.6);
        Assert.Equal((1000, 1), (session.MonsterLife(0), session.BossStateValue(0, "second_phase_epk") ?? 0));
        Run(session, change + 8.65, change + 16.7);
        _ = session.DamageMonsterQuietly(0, 100, change + 16.7).ToList();
        Assert.Equal(1000, session.MonsterLife(0));                                                      // to the clip's end
        Run(session, change + 16.75, change + 17);
        _ = session.DamageMonsterQuietly(0, 100000, change + 17).ToList();
        Assert.Equal(0, session.MonsterLife(0));                                                         // the second life is the last
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Ursea_opens_her_belly_only_while_she_lives(bool dies, int opened)
    {
        // c_section_01 as her .ao has it.
        var session = Fight(Boss(Ursea, ("MeleeAtAnimationSpeedBoss", "melee", null, 0), ("CTS3MidwifeBoss", "change_to_stance3", null, 0)),
            "CTS3MidwifeBoss", "belly_epk", new(8033, new() { ["belly_epk"] = [1945], ["give_birth"] = [3000] }));
        Run(session, 0, 3);
        _ = session.DamageMonsterQuietly(0, 100000, 3).ToList();
        double change = Run(session, 3.05, 20, () => session.BossPhase(0) == 1);
        Assert.False(double.IsNaN(change));
        Run(session, change + 0.05, change + 1);
        if (dies) _ = session.DamageMonsterQuietly(0, 100000, change + 1).ToList();
        Assert.Equal(dies ? 0 : 500, session.MonsterLife(0));
        Run(session, change + 1.05, change + 9);
        Assert.Equal(opened, session.BossStateValue(0, "belly_epk") ?? 0);
    }

    [Fact]
    public void The_map_copies_of_the_data_file_change_stage_with_moves_in_both()
    {
        var bosses = Poe2BossesLate.Load(DataFile());
        if (bosses.Count == 0) return;   // data/ not generated on this machine
        foreach (string id in new[] { Nero + "MAP_", Ursea + "MAP_", Thrax + "MAP" })
        {
            var plan = Poe2BossesLate.Plan(bosses[id]);
            Assert.Equal(2, plan.Phases.Count);
            Assert.All(plan.Phases, p => Assert.True(p.Moves.Count >= 3, $"{id}: {p.Name} has {p.Moves.Count}"));
            var change = plan.Phases[1].Change!;
            Assert.Contains(bosses[id].Skills!, s => s.Effect == change.Effect);
            foreach (var p in plan.Phases) Assert.DoesNotContain(p.Moves, m => Poe2BossesLate.LeftOut.Contains(m.Effect));
        }
    }

    // bosses-late.json has the Act 5 rows once bosses_late.py has been run again: until then there is nothing to check here.
    [Fact]
    public void Every_Act_5_boss_of_a_new_data_file_has_a_script()
    {
        var bosses = Poe2BossesLate.Load(DataFile()).Values.Where(b => b.Areas.Any(a => a.Kind == "act5"))
            .ToDictionary(b => b.Id);
        if (bosses.Count == 0) return;
        // The campaign's 14, and the bosses of the Conquerors league's sites whose WorldAreas row has Act 5 too.
        Assert.Equal(14, bosses.Values.Count(b => b.Areas.Any(a => a.Area.StartsWith("G5_", StringComparison.Ordinal))));
        Assert.Equal(["BitterGuyBossConquerorsBoss_", "GuillotineExecutionerConquerorsBoss_", "PrisonerConquerorsBoss"],
            bosses.Values.Where(b => !b.Areas.Any(a => a.Area.StartsWith("G5_", StringComparison.Ordinal)))
                .Select(b => { Assert.All(b.Areas, a => Assert.StartsWith("Conquerors_", a.Area)); return b.Id[(b.Id.LastIndexOf('/') + 1)..]; })
                .Order(StringComparer.Ordinal));
        var registry = new BossRegistryPoe2();
        InstanceSessionPoe2.RegisterLate(registry, bosses);
        Assert.Equal(["PrimordialBlightedCore"], bosses.Keys.Where(id => registry.Find(id) is null).Select(id => id[(id.LastIndexOf('/') + 1)..]));
        Assert.All(new[] { Lumerius, Nero, Ursea, Thrax }, id => Assert.Equal(2, registry.Find(id)!.Phases.Count));
    }

    static string DataFile(string name = "bosses-late.json")
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "GameServer.slnx"))) return Path.Combine(d.FullName, "data", "poe2", name);
        return "";
    }
}
