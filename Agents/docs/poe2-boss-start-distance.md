# From how far the bosses start their attacks

The bosses whose attacks at the ground now start nearer than their script says, by the 1.0 client's range test (PORTING-POE2.md, "A slam starts at the
client's distance"). *Starts from*: the hand's maximum attack distance - 1, in cells to the aimed cell; the number behind an action is the script's farthest
distance, from which the boss now walks in. 271 attacks at the ground and 10 melees (marked m, which start within the swing's reach), 71 bosses.

| Boss (variety) | Starts from | Actions |
|---|---|---|
| CrowBellBoss_ | 15 | CrowbellSlamWaveEAA 35, CrowbellBellSlamEAA 30, CrowbellBellWhirlEAA 40 m |
| GuillotineExecutioner | 28 | none left: recorded on the official server (28 Dec 2026, 1.0.1, one fight) he leaps from 61 cells (once) and stands still for the trigger slam 22, 35, 43 and 52 cells from her (its record adds 60 to the hand's distance). GAExecutionerMegaSlam keeps the 28. The script from the guides (`Game_POE2_EXECUTIONER_RECORDED=0`): EAAExecutionerLeapSlam 40, MAASExecutionerBossTriggerSlam 60 m |
| MudBurrowerTailBoss_ | 45 | MudBurrowerTailSweepGA 46, MudBurrowerTailSlamGA 60, MudBurrowerTailSlamFarGA 99 |
| SwollenMillerBoss | 13 | SwollenMillerSlam 45, SwollenMillerMeleeTrampleCombo 40 m |
| TheRustKingBoss | 15 | RustKingClawCascadeEAA 40, RustKingSwordRainEAA 40, RustKingMeleeCombo 22 m |
| ChimeraWetlandsBoss | 19 | GAChimeraBossGroundslam 40, EAAChimeraBossForwardDash180 40, EAAChimeraBossWindBlast180 40 |
| ChimeraUltimatumBoss__ | 19 | GAChimeraBossGroundslam 45, EAAChimeraBossForwardDash180 50, EAAChimeraBossWindBlast180 50, EAAChimeraBossDodgeBackwards 50 |
| MutantBird2 | 29 | EAAMutantBirdVomitPeck 50, GAMutantBirdBirdStorm 30 |
| MutantBird2NOUltimatum | 29 | EAAMutantBirdVomitPeck 50, GAMutantBirdBirdStorm 30 |
| Balbala | 12 | BalbalaFlickerCloneStrike 40, EAABalbalaDaggerSummonMultiThrow 40, EAABalbalaCombo 40 |
| SaltGolemBoss | 16 | GARattleCageMelee 17, EAARattleCageSlamRuckus 50, GARattleCageSlam 17, EARattleCagePulse 50, EAARattleCageFissureSlams 50 |
| MastodonBoss | 24 | MastodonSlam 40, MastodonDualSwipe 40, MastodonAttackRightTurnHalf 40, MastodonAttackLeftTurnHalf 40 |
| RathbreakerBoss | 13 | GARathbreakerEnrageSlam 40, EAARathbreakerLacerateSlam 40 |
| PerennialKingHumanBoss | 13 | GAPerennialKingSwordSlam 40 |
| RudjaDreadEngineer | 18 | EAARudjaEnragedAttacks 40 |
| QuadrillaBoss | 26 | EAAQuadrillaBossSlam 40 |
| BlackJaw | 15 | GABlackJawSlam 40, EASBlackJawFireBreathLacerate 40, EASBlackJawFireBreathSpin 40, GABlackJawSlamFire 40, EAABlackJawTripleSlam 40 |
| QueenofFilfthBoss_ | 29 | EASQueenOfFilthDoubleSlam 40, EASQueenOfFilthRollSlam 40, GAQueenOfFilthOverheadSlam 40 |
| CaptainRothBoss | 26 | GACaptainRothSlam 27, GSCaptainRothGhostAnchor 27, GACaptainRothSlamAnchorImpact 29 |
| VaalForgemaster | 23 | EAAVolcanicFissure 40 |
| PrisonerBoss | 28 | GAPrisonerBossIcePunch 69, GAPrisonerBossDoubleFistSlam 29, GAPrisonerBossSpearGroundslam 29, GAPrisonerBossSpearRendToss 79, GAPrisonerBossGigaCleave 45, GAPrisonerBossSpearGroundslamMega 29 |
| GreatWhiteOne | 15 | EAASharkBossDiveCloseRange 50, EAASharkBossDiveMediumRange 50, EAASharkBossDiveLongRange 50, EAASharkBossDiveMediumRangeNoBurrow 50, GASharkBossBurrowedBite 16 |
| ArenaBeastBoss | 27 | GAArenaBeastSlam 28, EASGoblinArenaBeastCombo 50, GAArenaBeastBossBigSlam 28, GAArenaBeastBossShockwave 28, EAABlindBeastDash 50, EASArenaBeastBossFissureSlams 50 |
| YamaBoss | 15 | GAYamaTotemPhaseEnd 36, EAAYamaTotemRelocate 50, GAYamaTotemRelocate 36 |
| KaruiCaptainBoss | 22 | EAAKaruiCaptainBossJadeStomp 50, EAAKaruiCaptainBossRollingSlamCombo 50, GAKaruiCaptainBossSpiritChieftainSlam 48 |
| KaruiCaptainBoss_2 | 13 | GAKaruiCaptainBoss2PustulePop 134, EAAKaruiCaptainBoss2SlamCombo 50, EAAKaruiCaptainBoss2StabSpirals 50, EAAKaruiCaptainBoss2LeapSlam 50 |
| KaruiCaptainBoss_3 | 33 | EAAKaruiCaptainBoss3PustulePropagator 50 |
| BaronBossHumanForm | 20 | GABaronHumanEpicThrust 70, EAABaronHumanLacerateSlam 45 |
| BaronBossHumanFormMap | 20 | GABaronHumanEpicThrust 70, EAABaronHumanLacerateSlam 45 |
| BaronBossCorruptedWolfForm | 16 | EAABaronCorruptWolfBloodTeleSlam 40, MAASBaronBoss180Slash 25 m |
| BaronBossCorruptedWolfFormMap | 16 | EAABaronCorruptWolfBloodTeleSlam 40, MAASBaronBoss180Slash 25 m |
| IceWendigo | 13 | GAIceWendigoTailSwipe 30, GAIceWendigoEmergeAttack 30 |
| PerennialKing | 17 | GAPerennialKingGlassSwordSlam 40, EAAPerennialKingGlassSwordFence 40, GAPerennialKingAxeCleave 40 |
| ImperialGraveyardKnight | 27 | GAImperialGraveyardKnightFireSwordSlam1 30, GAImperialGraveyardKnightFireSwordSlam2 30, GAImperialGraveyardKnightLightningSwordCleave 30, GAImperialGraveyardKnightMinionSwordThrust 30 |
| CyclopsBoss_ | 18 | GACyclopsBossBallSmack 30, GACyclopsBossBallChainSlice 30, GACyclopsBossThrowSlam 30, GACyclopsBossComboEndClose 30, GACyclopsBossComboEndMid 30, GACyclopsBossComboEndFar 30, GACyclopsBossHulkSmashTriggered 30, GACyclopsBossHulkSmashChanneled 30, GACyclopsBossThrowFireSlam 30, GACyclopsBossBallSmackRedFlash 30, GACyclopsBossBallChainSliceRedFlash 30 |
| HarbourGuardBoss | 25 | GAHarborBossFlailSlam 30, GAHarborBossFlamewallStomp 30, GAHarborBossChargeStomp 30, GAHarborBossChargeBash 30, GAHarborBossFlailSpin 30 |
| FallenGodMiniboss_ | 20 | EAAFallenGodLacerate 30, GAFallenGodBossFireSlam 30, GAFallenGodLacerateLeft 30, GAFallenGodLacerateRight 30 |
| TwilightOrderHighPriestBoss | 13 | GAHighPriestLasersStaffSlam 30, GAHighPriestLasersStaffSlamCorrupted 30 |
| EssiePaulius_Paulius | 18 | GAPauliusGigaSlam 30, GAPauliusFocusedSlam 30, EAAPauliusMaceOfTheGods 30, GAPauliusMaceOfTheGods 30, GAPauliusFocusedSlamBarriersDamage 30, EAAPauliusShieldBash 30, GAPauliusShieldSlamBarrierDamage 30, GAPauliusLeapSlam 30, GAPauliusLeapSlam2 30 |
| MidwifeBoss | 25 | EAAMidwifeBossDualWieldCombo1 30, GAMidwifeBossScissorCombo1 30, GAMidwifeBossScissorCombo2 30, GAMidwifeBossScissorCombo3 30, GAMidwifeBossScissorChase 30, GAMidwifeBossDualWieldCombo1Impact 30, GAMidwifeBossDualWieldChase 30, GAMidwifeBossBellyKnockback 30, GAMidWifeBossComboLacerate 30 |
| ManorGargoyleBoss | 17 | DTTManorGargoyleLeapSlam 40, MAASManorGargoyleSweep 25 m, MAASManorGargoyleCleave 35 m |
| ChaosGodOwlBoss__ | 17 | EAAChaosGodOwlBossDiveBomb 50, EAAChaosGodOwlBossDashKick 50, EAAChaosGodOwlBossNighttimeDaytime 50 |
| SentinelMaceBoss__ | 22 | GAMarakethSentinelMaceBossBasicSlam 43, GAMarakethMaceBossHeavySlam 39, EAAMarakethSentinelMaceBossMarkerSlam 50, GAMarakethSentinelMaceBossMultiSlam 43 |
| SentinelUnarmedBoss__ | 14 | GAMarakethSentinelUnarmedBossFistSlam 15, EAAMarakethSentinelUnarmedBossFootSlam 50 |
| TheTrialmaster_ | 27 | GATrialmasterBloodSlamBuildUp 28 |
| Shakari_ | 34 | GAScorpionBossUprightDive 35, GAScorpionBossLeapDive 35, GAScorpionBossStabTailSlam 35 |
| DoomBoss | 13 | GSDoomBossSummoningSlam 34, GSDoomBossSummoningSlamMarker 14 |
| GemlingBoss | 29 | GAGemlingBossEmpoweringWarcry 30, GAGemlingBossSlipAttackLeft 30, GAGemlingBossSlipAttackRight 30, GAGemlingBossGemBlastSlam 30, GAWhirlingBladeTickDamage 30, GAWhirlingBladeTickDamage2 30, GAWhirlingBladeTickDamageWide 30, GAGemlingBossMeleeSlam 30 |
| RitualWendigoBoss | 17 | GARitualWendigoBossRemoteFistLeft 168, GARitualWendigoBossRemoteFistRight 168, GARitualWendigoBossFistSlam 18, GARitualWendigoBossHeadSlam 18, GARitualWendigoBossShadowArmVacuumKnockdown 18, EAARitualWendigoP2_BackwardsSwipeout 50, EAARitualWendigoP2_SlamMeteor 50, EAARitualWendigoP2_SlamMeteorCombo 50, EAARitualWendigoP2_BossTaunt 50 |
| TheArchitect | 8 | GAArchitectBossRepulseSlam 89 |
| TheBeastPhase3 | 34 | GATheBeastPhase3SpreadRoots 35, GATheBeastPhase3FleshWallSlam 75 |
| TheBeastPhase2_ | 24 | GATheBeastPhase2MeleeSlam 125, EAATheBEastPhase2CorruptingRoar 50 |
| TwilightOrderTenderizer | 17 | GATwilightOrderTenderizerGroundSlam 30, GATwilightOrderTenderizerBeginPerformance 30 |
| DreamDoryani | 13 | GADreamDoryaniPowerSlamLandingImpact 54, GADreamDoryaniUpperCutStun 64 |
| TavakaiDreamBoss | 29 | EAATavakaiDreamBossJadeStomp 50, EAATavakaiDreamBossJadeSunder 50, EAATavakaiDreamBossTripleSlam 50, EAATavakaiDreamBossUnhinged 50 |
| CountessDreamBoss | 27 | EAACountessDreamBossSwordSpinnerSummon 50, EAACountessDreamBossSwordFanPortal 50, EAACountessDreamBossDoubleSlam 50, EAACountessDreamBossDoubleSlamPortal 50, EAACountessDreamBossPortalDashFwd 50, EAACountessDreamBossPortalDashLeft 50, EAACountessDreamBossPortalDashRight 50 |
| BitterGuyBossConquerorsBoss_ | 10 | GABitterGuyConquerorsLightningSlam 30, GABitterGuyConquerorsLightningSlamBack 30, GABitterGuyConquerorsFissureDamage 30 |
| BloodPriestessConquerorsBoss | 8 | EAABloodPriestessBloodSlash 30, EAABloodPriestessCloneStrike 30, GABloodPriestessBloodSlash 30, GABloodPriestessCloneStrikeLeft 30, GABloodPriestessCloneStrike 30, GABloodPriestessGorrillaSlam 30, GABloodPriestessWhirlingBladesDamage 30 |
| BloodPriestConquerorsBoss | 13 | EAABloodPriestBossSacrifice 30 |
| GuillotineExecutionerConquerorsBoss_ | 28 | GATwilightExecutionerConquerorBasicSlam 30, GATwilightExecutionerConquerorsChargedSlam 30, EAATwilightExecutionerConquerorsLeapSlam 30, GATwilightExecutionerConquerorsLeapSlamAxe 30, GATwilightExecutionerConquerorsLeapSlamImpact 30 |
| PrisonerConquerorsBoss | 28 | GAPrisonerConquerorsBossGroundSlam 29 |
| SentinelMaceConquerorsBoss | 22 | GAMarakethSentinelMaceBossBasicSlam 30, GAMarakethMaceBossHeavySlam 30, EAAMarakethSentinelMaceBossMarkerSlam 30, GAMarakethSentinalMaceBossMarkerSlamImpact 30, EAAMarakethSentinelMaceBossMultiSlam 30, GAMarakethSentinelMaceBossFootStepSlam 30, GAMarakethSentinelMaceBossMultiSlam 30 |
| SentinelUnarmedConquerorsBoss | 14 | GAMarakethSentinelUnarmedBossFistSlam 30, GAMarakethSentinelUnarmedBossFistSlamFrontalCone 30, EAAMarakethSentinelUnarmedBossFootSlam 30, GASMarakethSentinelUnarmedBossFootSlamImpact 30, GAMarakethSentinelUnarmedBossFootSlamWave 30, GAMarakethSentinelUnarmedBossFootSlamWaveLeft 30, GAMarakethSentinelUnarmedBossFootSlamWaveRight 30 |
| FrozenOneConquerorsBoss | 19 | GAFrozenOneIcicleCrashImpactWall 30, GAFrozenOneCascadeSlam 30 |
| FireBeastConquerorsBoss | 27 | EAAFireBeastSlashCombo 30, EAAFireBeastMultiSlam 30, GAFireBeastBasicSlam 30, EAAFireBeastMultiSlamEnraged 30, GAFireBeastFlameBreathe 30, GAFireBeastGroundSlashEnraged 30, GAFireBeastGroundSlash 30, GAFireBeastMultiSlamFlameWave 30, GAFireBeastMultiSlamFinalSlam 30, GAFireBeastLeapImpact 30, GAFireBeastGeyserSlam 30, GAFireBeastBasicSlamSpammable 30 |
| CaptainSandstormConquerorsBoss | 24 | GACaptainSandSlam 30, GSCaptainSandTitanDropSlam 30, GACaptainSandCannonImpactWall 30, GACaptainSandCannonImpactFloor 30, GACaptainSandSlamAnchorImpact 30 |
| FaridunOlrothConquerorsBoss | 13 | EAAChronoPrinceManySidedStrike 30, EAAChronoPrinceLacerate 30, EAAChronoPrinceCloneSplitStrike 30, EAAChronoPrinceFirstThrow 30, EAAChronoPrinceRepeatThrow 30, GAChronoPrinceGroundSlam 30, GAChronoPrinceRuptureSlam 30, GAChronoPrinceEmpoweredRuptureSlam 30, GAChronoPrinceLacerate1 30, GAChronoPrinceLacerate2 30, GAChronoPrinceLacerate3 30, GAChronoPrinceDash1 30, GAChronoPrinceDash2 30, GAChronoPrinceDashLong 30, GAChronoPrincePostDash2 30, GAChronoPrinceCloneSplitStrikeDetonate 30, GAChronoPrinceLeapSlamImpact 30, GAChronoPrinceCloneSplitStrikeLacerate 30 |
| ViperNapuatziConquerorsBoss | 14 | EAAViperNapuatziDashForward 30, EAAViperNapuatziDashBackward 30, EAAViperNapuatziDashLeft 30, EAAViperNapuatziDashRight 30, GAViperNapuatziSnakeWave 30, GAViperComboEndSlam 30, EAAViperNapuatziCycloneEndNoTurn 30, EAAViperNapuatziCycloneEndTurn 30 |
| ShakariConquerorsBoss | 34 | GAScorpionBossUprightDive 35, GAScorpionBossLeapDiveMap 35, GAScorpionBossStabTailSlam 35 |
| IcyOwlConquerorsBoss | 17 | EAAIceOwlBossDashKick 30, EAAIceOwlBossDiveBomb 30, EAAIceOwlBossDashLeftShort 30, EAAIceOwlBossDashRightShort 30, GAIceOwlBossDashKickLacerateLeft 30, GAIceOwlBossDashKickLacerateRight 30, GAIceOwlBossDiveBombImpact 30 |
| HusbandMonster | 10 | HusbandMonsterCleave 35 m, HusbandMonsterCleaveEmpowered 40 m |

The Mud Burrower's tail and the King in the Mists do not walk, so they keep their scripts' distances. Whether the client lets something that cannot
walk start from anywhere is not proved (a film of the tail's far slam from 60 cells would show it).

## A move whose range ends before the place where the monster stops

Without a move that fits, a monster walks up to its hand's distance + 1 or 2 cells and stands. A move used only from nearer than that never happened at a player who
stands still: 31 moves of the bosses (of 2478) and 246 of the other monsters' (of 1064). `BossReachPoe2Tests` puts each move alone before a player 40 cells away.

- READ (build 27491293): the client takes the action it is told, walks on until that action's range test holds (0x1421fec50, at the ground 0x1421feeb0) and then plays
  the clip. A spell of the common class (slot +0x278, 0x141d812f0) has a maximum of 120, an attack the hand's distance and its bonus.
  A `monster_projectile_weapon` (1.0.1: table 0x143820e68, 0x141fa5430) has 100 + `spell_maximum_action_distance_+%` (of the bosses' 181: 146 have 0, 27 have -30, 6 have -22, 2 have +80)
  where the fourth column of its `MonsterProjectileAttack` row is false, as it is for all of them, else the hand's distance. `Game_POE2_SHOT_START=0`: from anywhere.
- OURS, as the monsters' AI is not in the client: that they pick a move they are too far for, and how often (an everyday move takes an even turn with the plain swing).
- Bosses: no move's range ends before the boss's reach (`MostCells`); `effect_driven_attack` starts from the hand's distance like the other attacks at the ground.
- Others: a ready move brings the monster into its range first (`KitStepBounds`), and so does an everyday one whose turn it is; one without a plain swing uses its melee moves;
  an archer's attack at the ground has its hand's distance, not 1. `Game_POE2_KIT_WALKS_ON=0` turns this off (it also turns off the next point, for bosses too).
- Where two bodies touch at or up to 3 cells outside of that distance (hand 11, bodies 7 and 4) no walk helps: the action starts there and is aimed that much short of the
  target, which the client's test on the aimed cell allows. INFERRED, not seen in the game; what the game's own server aims at then is not known.
- Cooldowns are shared by group (`GrantedEffectsPerLevel.CooldownGroup`, `cooldownGroup` in the exported files; a file without it: each move has its own). READ (27491293): a use
  starts its cooldown on every record of the same group, 66 excepted (0x1422a13f0, 0x1422a1890). In the data the groups are mostly the left and right or near and far forms of one
  move. INFERRED: that it holds for monsters the server plays. `Game_POE2_SHARED_COOLDOWNS=0` turns it off. The data has no weights, and names no AI script for nearly all of these
  moves: how often a ready move is picked stays OURS.
- Left as they are, 1 and 21 moves named in the test: most have a shape or a radius that takes nobody from as near as the bodies let them come. 332 more wait for the player to
  move: dashes that need room, and what a monster that keeps its distance does only near.
