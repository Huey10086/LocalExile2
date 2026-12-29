namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// From which share of his life on a campaign boss uses an attack ("At 90 % health, Leap Slam is added"). A step of this kind is no phase: it holds
/// nobody, plays nothing and takes nothing away; the move is only not picked before.
/// <para>THE SHARES ARE FROM A GUIDE (poe-vault's boss guides, read 2026-12-26), not from the game's files: the client has none, the server decides them.
/// WHICH MOVE A NAME OF THE GUIDE MEANS IS OURS, from the skill's id and what the guide says the attack looks like. Names that fit no single move are left out
/// (the list at the end). Only the campaign's own varieties: no guide says it of their map copies.</para>
/// Game_POE2_BOSS_ATTACK_STEPS=0: every move from the start, as before.
/// </summary>
public static class BossAttackStepsPoe2
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_ATTACK_STEPS") != "0";

    // The last part of the variety's id, then the move's effect and the share; behind it the guide's name for it.
    private static readonly Dictionary<(string Variety, string Effect), double> Opens = new()
    {
        // Burrow ("four times quickly"): the guide says 80, on the official server it came at 86 (nothing but shots down to 90).
        [("MudBurrowerHeadBoss", "MudBurrowerBurrowSpam")] = DevourerRecordedPoe2.Enabled ? 0.9 : 0.8,
        [("MudBurrowerHeadBoss", "MudBurrowerEpicBurrowNoRetarget")] = 0.75,               // Eruption
        [("CarnivorousPlantEaterOldForest_", "CarnivorousPlantOrbProjectile")] = 0.9,      // Volatile Orb
        [("CarnivorousPlantEaterOldForest_", "EASCarnivorousPlantBossHammerSlam")] = 0.85, // Volatile Slam
        [("CarnivorousPlantEaterOldForest_", "EASAzmeriCarnivorousPlantScreechVines")] = 0.85,   // Summon Vines
        [("CarnivorousPlantEaterOldForest_", "GTCarnivorousPlantBossVolatileTrees")] = 0.7,      // Volatile Vines
        [("TheRustKingBoss", "RustKingHurricaneProjectile")] = 0.75,                       // Shard Volley
        [("TheRustKingBoss", "RustKingBossSummonSkeletonsGT")] = 0.65,                     // Summon Army
        [("FungusBehemoth", "EASFungusBehemothBarrage")] = 0.9,                            // Barrage
        [("FungusBehemoth", "FungusBehemothWarpEnemiesToSwamp")] = 0.85,                   // Slam (it puts the player into the pool)
        [("FungusBehemoth", "SSMFungusBehemothVine")] = 0.75,                              // Summon Vines
        [("FungusBehemoth", "GPSFungusBehemothTreeTrunk")] = 0.6,                          // Throw Rock (what is left over; the least sure of this boss)
        [("BitterGuyBoss", "BitterGuyBrutusSlam")] = 0.75,                                 // Sunder
        [("HusbandMonster", "HusbandMonsterBlazingLance")] = 0.75,                         // Sunder (two lines to the sides)
        [("HusbandMonster", "HusbandMonsterCleaveEmpowered")] = 0.75,                      // not in the guide: kept where our script had it
        [("HusbandMonster", "EASHusbandCallSpirits")] = 0.65,                              // Summon Asinia (it wakes her apparition)
        [("WifeMonster", "GTWifeMonsterBoneWall")] = 0.75,                                 // Bone Cage
        [("WifeMonster", "EASWifeSummon90")] = 0.65,                                       // Summon Draven (it wakes his apparition)
        [("CrowBellBoss_", "CrowbellBellWhirlEAA")] = 0.25,                                // Bell Swing ("swings bell around himself twice")
        [("GuillotineExecutioner", "GAExecutionerMegaSlam")] = 0.9,                        // Slam
        [("GuillotineExecutioner", "EAAExecutionerLeapSlam")] = 0.9,                       // Leap Slam
        [("GuillotineExecutioner", "MAASExecutionerBossTriggerSlam")] = 0.9,               // Sunder
        [("GuillotineExecutioner", "EAAExecutionerSummonTaunt")] = 0.8,                    // Reinforcements Call
        [("GuillotineExecutioner", "EASExecutionerGuillotineDrop")] = 0.75,                // Guillotine Drop
        [("VoodooKingBoss2", "EASVoodooKingSummonEffigy")] = 0.95,                         // Affliction Totems
        [("ManorGargoyleBoss", "DTTManorGargoyleLeapSlam")] = 0.9,                         // Leap Slam
        [("ManorGargoyleBoss", "EASManorGargoyleFlameBreath")] = 0.9,                      // Fire Breath
        [("ManorGargoyleBoss", "GTManorGargoyleProjectileBarrage")] = 0.75,                // Flame Mortar
        [("SerpentClanCasterBoss", "GSSerpentCasterBossSnakeSwarm")] = 0.9,                // Bone Snakes
        [("SerpentClanCasterBoss", "GTSerpentClanBossDeceleratingProjectiles")] = 0.8,     // Projectile Nova
        [("SerpentClanCasterBoss", "EASSerpentBossCurseWallNuke")] = 0.7,                  // Bone Cage
        [("ForsakenSon", "EASForsakenSonDoubleLacerate")] = 0.9,                           // Fire Wave ("slams his axes together")
        [("ForsakenSon", "EASForsakenSonDoubleSlam")] = 0.75,                              // Infernal Sunder ("slams the ground")
        [("PerennialKingHumanBoss", "GAPerennialKingSwordSlam")] = 0.9,                    // Flameblast Slam
        [("PerennialKingHumanBoss", "GSPerennialKingBigBeam")] = 0.9,                      // Lightning Beam
        [("GiantSkeletonSnakeBoss_", "EASGiantSnakeBossFlameBreathStart")] = 0.9,          // Fire Breath
        [("GiantSkeletonSnakeBoss_", "EASGiantSnakeBossFlameBlastTrap")] = 0.8,            // Fire Sigils
        [("DredgeFiendShamanBoss", "EGDredgeShamanBossDetonateDead")] = 0.9,               // Corpse-exploding Slam
        [("QuadrillaBoss", "EAAQuadrillaBossSpin")] = 0.75,                                // Cyclone Swings
        [("QuadrillaBoss", "DTTQuadrillaCommandoRoll")] = 0.75,                            // Roll
        [("ChimeraWetlandsBoss", "MPSChimeraWetlandsBossLightningBreath")] = 0.9,          // Lightning Orbs
        [("ChimeraWetlandsBoss", "DTTChimeraBossLeap")] = 0.9,                             // Diving Slam
        [("ChimeraWetlandsBoss", "EASChimeraWetlandsBossDragonBreath")] = 0.7,             // Gliding Fire Breath
        [("ChimeraWetlandsBoss", "MPSChimeraWetlandsBossChaosSpray")] = 0.7,               // Poison Cone
        [("BlackJaw", "DTTBlackJawLeap")] = 0.65,                                          // Leap Slam; the Slam Combo is his step at 65
        [("BlackJaw", "GABlackJawSlamFire")] = 0.65,                                       // Fire Sweep
        [("BlackJaw", "EASBlackJawFireBreathSpin")] = 0.5,                                 // Flame Frenzy ("circle of fire around him")
        [("VaalStatueBoss", "EASVaalBossStatueLaserCrisCross")] = 0.5,                     // Lightning Grid
        [("VaalStatueBoss", "MDVaalBossStatueFocusExplosion")] = 0.5,                      // Lightning Explosion
        [("VaalForgemaster", "EAAVolcanicFissure")] = 0.9,                                 // Molten Rupture
        [("VaalForgemaster", "SOFissureSlamSpike")] = 0.9,                                 // its stalagmites
        [("VaalForgemaster", "EGDetonateWarcry")] = 0.9,                                   // Seismic Cry
        [("VaalForgemaster", "GTVaalForgeBossSunder1")] = 0.8,                             // Molten Sunder
        [("VaalForgemaster", "EASForgeBossBrandExplosion")] = 0.75,                        // Exploding Sigil
        [("VaalForgemaster", "DTTForgeBossLeapLava")] = 0.75,                              // into the lava, for the Lava Waves (his step at 75)
        [("QueenofFilfthBoss_", "EASSummonSpecificInbreds")] = 0.9,                        // summons minions
        [("VaalSunWorshipperBoss", "EASSunWorshipperSummonNeutronStar")] = 0.8,            // Black Hole Sun
        [("VaalSunWorshipperBoss", "GPSSunWorshipperStarSwarm")] = 0.8,                    // Fire Orb Swarm
        [("VaalSunWorshipperBoss", "SGLSunWorshipperEyeLaser")] = 0.7,                     // Gamma Ray
        [("VaalSunWorshipperBoss", "SunWorshipperFireLaser")] = 0.7,                       // the same ray
        [("DoryaniPast", "SODoryaniHumanBossSolarOrb")] = 0.9,                             // Flame Orbs
        [("DoryaniPast", "EDSDoryaniHumanBossFlameblast")] = 0.9,                          // Flameblast
        [("DoryaniPast", "EDSDoryaniHumanBossFlameblastSelf")] = 0.9,
        [("DoryaniPast", "EASDoryaniHumanBossCrystalTraps")] = 0.75,                       // spike traps (another guide, maxroll)
        [("DoryaniPast", "EASDoryaniHumanBossActivateMechanism")] = 0.75,                  // the altar (the same)
        [("DoryaniMech", "GSDoryaniCrabFrostLaserCorrupt")] = 0.4,                         // Vaal Ice Beam
    };

    // Where one recording of the official server (28 Dec 2026, 1.0.1, one fight each) says otherwise than the guide: the share lies between the last action that
    // was not it although it was ready, and the first time it came at once. Null: the recorded script has no such move or no such step.
    static BossAttackStepsPoe2()
    {
        Recorded(FungusRecordedPoe2.Enabled, "FungusBehemoth",
            ("EASFungusBehemothBarrage", 0.75),         // not at 87.6 %, at 69.9
            ("EASFungusBehemothBackup", 0.6),           // the vines: not at 60.1, at 57.3
            ("SSMFungusBehemothVine", null),            // (what that action sets off)
            ("GPSFungusBehemothTreeTrunk", 0.4));       // not at 40.4, at 33.7
        Recorded(PraetorsRecordedPoe2.Enabled, "HusbandMonster", ("EASHusbandCallSpirits", 0.9) /* not at 98.1, at 86.9 */, ("HusbandMonsterCleaveEmpowered", null));
        Recorded(PraetorsRecordedPoe2.Enabled, "WifeMonster", ("EASWifeSummon90", 0.9));    // not at 91.2, at 75.4; its own name says 90
        Recorded(LachlannRecordedPoe2.Enabled, "BitterGuyBoss", ("BitterGuyBrutusSlam", null));   // the fifth of his fixed row
        static void Recorded(bool on, string variety, params (string Effect, double? Share)[] steps)
        {
            if (!on) return;
            foreach (var (effect, share) in steps) if (share is { } from) Opens[(variety, effect)] = from; else Opens.Remove((variety, effect));
        }
    }

    // Left out, no single move fits: the Devourer's Poison Barrage (30), the Rust King's Whip Combo (50), Lachlann's Spirit Eruption (85) and Stomp (75),
    // the King's two Rituals (75), Rudja's Explosive Frail (90) and Cluster Grenade (75),
    // Silverfist's Combo Attack (90), Xyclucian's Frostwall (90), Ketzuli's second black hole (30), the Triumph's own steps at 90, 70 and 60.

    /// <summary>The share of the boss's life from which on he uses the move; 1: from the start.</summary>
    public static double Of(string? varietyId, string? effect) =>
        varietyId is not null && effect is not null && Opens.TryGetValue((varietyId[(varietyId.LastIndexOf('/') + 1)..], effect), out double share) ? share : 1;

    /// <summary>The boss's own script with the shares on its moves. Whether they count is asked when he picks (<see cref="Enabled"/>).</summary>
    public static BossScriptPoe2? Apply(string varietyId, BossScriptPoe2? script) =>
        script is null || !script.Phases.Any(p => p.Moves.Any(m => Of(varietyId, m.Effect) < 1)) ? script
        : script with { Phases = [.. script.Phases.Select(p => p with { Moves = [.. p.Moves.Select(m => Of(varietyId, m.Effect) is < 1 and var share ? m with { OpensBelow = share } : m)] })] };

    /// <summary>All of them, for the tests: each names a move its boss's script has.</summary>
    public static IEnumerable<(string Variety, string Effect, double Share)> All => Opens.Select(o => (o.Key.Variety, o.Key.Effect, o.Value));
}
