namespace GameServer.Core.World;

/// <summary>The damage types of PoE (DamageTypes order): the bit 1 &lt;&lt; type of an action hit's flags.</summary>
public enum Poe2DamageType { Physical = 0, Fire = 1, Cold = 2, Lightning = 3, Chaos = 4 }

/// <summary>How the server plays a spell (PORTING-POE2.md, wave 62). Chosen from the effect (<see
/// cref="Poe2Spells.KindOverrides"/>) or else from its ActiveSkillTypes.</summary>
public enum SpellKind
{
    /// <summary>No server behaviour: buffs, curses, minions, warcries (other agents' work) and spells without damage.</summary>
    None,
    /// <summary>Projectiles fly from the player towards the aim and hit the first monster on their way (or every one,
    /// piercing); an explosion part bursts where they stop (Spark, Firebolt, Fireball, Frostbolt, Freezing Shards).</summary>
    Projectile,
    /// <summary>A hit at the aim, after a delay for some (Lightning Bolt, Bone Blast, Comet, Frost Bomb, Hexblast).</summary>
    Area,
    /// <summary>A hit round the player (Ice Nova, Bone Cage, Enervating Nova).</summary>
    Nova,
    /// <summary>A beam that strikes the monster nearest the aim, then jumps to the nearest others (Arc).</summary>
    Chain,
    /// <summary>A ground effect at the aim that burns the monsters in it for its duration (Flame Wall).</summary>
    Ground,
    /// <summary>A storm at the aim whose bolts strike random monsters in its radius for its duration (Firestorm,
    /// Thunderstorm, Icestorm).</summary>
    Storm,
    /// <summary>An orb at the aim that pulses (Solar Orb) or strikes with chaining bolts (Orb of Storms) for its duration.</summary>
    Orb,
    /// <summary>Held: hits in a cone in front of the player each cast while the button is held (Incinerate, Flameblast).</summary>
    Channel,
    /// <summary>A hit in an area at the aim that leaves a damage over time on each monster hit, passed on when it dies
    /// (Contagion).</summary>
    Contagion,
    /// <summary>A bomb on the monster nearest the aim that explodes round it when its duration ends (Living Bomb).</summary>
    Bomb,
    /// <summary>The player moves to the aim and strikes round the place it arrives at (Lightning Warp).</summary>
    Travel,
}

/// <summary>A hit's damage of one type, in [Minimum, Maximum].</summary>
public sealed record SpellDamage(Poe2DamageType Type, int Minimum, int Maximum);

/// <summary>One part of a spell at a level, its constant and added stats merged: what it hits for, burns for and how
/// far and how long it reaches. Radii are in the stats' units, which the server takes as cells (a radius of 10 is
/// one metre; a cell is 250/23 world units, about a tenth of a metre).</summary>
public sealed record SpellPayload(string Id, IReadOnlySet<string> Flags, IReadOnlyDictionary<string, int> Stats,
    IReadOnlyList<SpellDamage> Hit, IReadOnlyList<(Poe2DamageType Type, double PerSecond)> Dot)
{
    public int Stat(string name, int fallback = 0) => Stats.TryGetValue(name, out int v) ? v : fallback;
    public bool Has(string flag) => Flags.Contains(flag);
    public bool Damaging => Hit.Count > 0 || Dot.Count > 0;
    /// <summary>Its own critical chance (GESSPL SpellCritChance), in 1/100 percent; a further set without one has the main set's (by Path of Building).</summary>
    public int Critical { get; init; }
    public int Radius => Stat("active_skill_base_area_of_effect_radius");
    public int SecondaryRadius => Stat("active_skill_base_secondary_area_of_effect_radius");
    public int DurationMs => Stat("base_skill_effect_duration");
    public int Projectiles => Stat("base_number_of_projectiles", 1);
    public int Chains => Stat("number_of_chains");
}

/// <summary>A spell as the server plays it at one gem level: its kind, cast time, cooldown and parts.</summary>
public sealed record SpellDef(string EffectId, SpellKind Kind, IReadOnlySet<string> Types, int CastMs, int CooldownMs, int Uses,
    IReadOnlyList<SpellPayload> Parts)
{
    /// <summary>The part that deals the spell's main hit: the first with damage that is not an explosion, an infused
    /// variant or a secondary part, else the first with damage.</summary>
    public SpellPayload? Main => Parts.FirstOrDefault(p => p.Hit.Count > 0 && !Poe2Spells.IsSidePart(p.Id))
        ?? Parts.FirstOrDefault(p => p.Damaging && !Poe2Spells.IsInfused(p.Id));

    /// <summary>The first part (the effect's StatSet): its constant stats hold the spell's radii and durations even when
    /// it deals no damage itself.</summary>
    public SpellPayload First => Parts[0];

    /// <summary>The explosion part (Firebolt, Fireball, Frostbolt), or null.</summary>
    public SpellPayload? Explosion => Parts.FirstOrDefault(p => p.Id.Contains("Explosion", StringComparison.Ordinal) && !Poe2Spells.IsInfused(p.Id));

    /// <summary>The secondary projectiles (Fireball's twelve from the explosion), or null.</summary>
    public SpellPayload? Secondary => Parts.FirstOrDefault(p => p.Id.Contains("SecondaryProjectile", StringComparison.Ordinal));

    /// <summary>A part with a damage over time (Essence Drain's, Flame Wall's burn), or null.</summary>
    public SpellPayload? DotPart => Parts.FirstOrDefault(p => p.Dot.Count > 0 && !Poe2Spells.IsInfused(p.Id));

    /// <summary>The cast time: base_spell_cast_time_ms of the main set when set, else CastTime, plus total_cast_time_+_ms.</summary>
    public int CastTimeMs => Math.Max(1, (First.Stat("base_spell_cast_time_ms") is int over and > 0 ? over : CastMs) + First.Stat("total_cast_time_+_ms"));
}

/// <summary>
/// PoE2's player spells as the server plays them (PORTING-POE2.md, wave 62), from the "spell" values of gems.json
/// (scripts/re/poe2/gems.py). <see cref="Resolve"/> gives a gem level's <see cref="SpellDef"/>; the session's spell engine
/// (InstanceSessionPoe2.Spells.cs) casts it.
/// </summary>
public static class Poe2Spells
{
    /// <summary>Spells whose ActiveSkillTypes alone do not say how they play.</summary>
    public static readonly IReadOnlyDictionary<string, SpellKind> KindOverrides = new Dictionary<string, SpellKind>
    {
        // Triggered by items (InstanceSessionPoe2.UniqueWeaponTriggers.cs): "Triggered" would make them None.
        ["UniqueDuskVigilTriggeredBlazingClusterPlayer"] = SpellKind.Projectile,
        ["UniqueEarthboundTriggeredSparkPlayer"] = SpellKind.Projectile,
        ["UniqueBreachLightningBoltPlayer"] = SpellKind.Area,
        ["GeyserPlayer"] = SpellKind.Area,
        ["BlazingGlarePlayer"] = SpellKind.Nova,
        ["BlessingOfLunarisBeamSpellPlayer"] = SpellKind.Area,
        ["ArcPlayer"] = SpellKind.Chain,
        ["GalvanicFieldBuffPlayer"] = SpellKind.Chain,   // of the type Buff; the bolts of its orb chain
        ["DarkPactPlayer"] = SpellKind.Area,   // of the type Minion for whose life it takes
        ["AbyssalPactPlayer"] = SpellKind.Area,
        ["ValakosChargePlayer"] = SpellKind.Chain,   // of Lightning Coil (InstanceSessionPoe2.ItemTriggers.cs)
        ["CorpsewadeCorpseCloudPlayer"] = SpellKind.Ground,   // of Corpsewade (InstanceSessionPoe2.SpellGas.cs)
        ["SkyfallPlayer"] = SpellKind.Area,   // of the type Minion for what comes out of its comet
        ["OrbOfStormsPlayer"] = SpellKind.Orb,
        ["SolarOrbPlayer"] = SpellKind.Orb,
        ["IncineratePlayer"] = SpellKind.Channel,
        ["FlameblastPlayer"] = SpellKind.Channel,
        ["ContagionPlayer"] = SpellKind.Contagion,
        ["LivingBombPlayer"] = SpellKind.Bomb,
        ["AbyssalLivingBomb"] = SpellKind.Bomb,   // Untether of The Master's Reach
        ["FlameWallPlayer"] = SpellKind.Ground,
        ["FirestormPlayer"] = SpellKind.Storm,
        ["IcestormPlayer"] = SpellKind.Storm,
        ["ThunderstormPlayer"] = SpellKind.Storm,
        ["FrostBombPlayer"] = SpellKind.Area,
        ["LightningWarpPlayer"] = SpellKind.Travel,
        ["BonestormPlayer"] = SpellKind.Projectile,
        ["BallLightningPlayer"] = SpellKind.Projectile,
        ["ExsanguinatePlayer"] = SpellKind.Chain,
        ["BoneCagePlayer"] = SpellKind.Nova,
        ["VolcanoPlayer"] = SpellKind.Area,
    };

    /// <summary>The projectile speeds (Projectiles ProjectileSpeed, world units per second) of the spells whose
    /// projectile is known by name; <see cref="DefaultProjectileSpeed"/> for the others.</summary>
    public static readonly IReadOnlyDictionary<string, int> ProjectileSpeeds = new Dictionary<string, int>
    {
        ["WeaponGrantedChaosboltPlayer"] = 3800,        // weapon_granted_chaosbolt: WandProjectileChaosbolt
        ["SparkPlayer"] = 1000,                // Metadata/Projectiles/Spark
        ["TriggeredEmpoweredSparkPlayer"] = 1000, ["TriggeredEmpoweredSparkPlayerTwo"] = 1000,   // poe2db.tw: "Projectile Speed: 10 metres per Second"
        ["UniqueEarthboundTriggeredSparkPlayer"] = 1000,   // Spark's action (ActionType 34)
        ["FireballPlayer"] = 1040,             // Metadata/Projectiles/GreaterFireball (SkillArtVariations fireball)
        ["FrostboltPlayer"] = 280,             // Metadata/Projectiles/GreaterFrostbolt (its art variation's row on 1.0)
        ["DarkEffigyProjectilePlayer"] = 1200, // Metadata/Projectiles/DarkEffigy (row 1769)
        ["FlameEffigyProjectilePlayer"] = 1200, // Metadata/Projectiles/FlameEffigy (row 1775)
        ["SoulrendPlayer"] = 800,              // Metadata/Projectiles/Soulrend
        ["EyeOfWinterPlayer"] = 225,           // Metadata/Projectiles/FrozenSphere
        ["FreezingShardsPlayer"] = 1600,       // Metadata/Projectiles/FreezingShards
        ["CrushingEarthPlayer"] = 3000,        // Metadata/Projectiles/CrushingEarthRock (row 2159)
        ["EmberFusilladePlayer"] = 3000,       // Metadata/Projectiles/BlazingCluster
        ["UniqueDuskVigilTriggeredBlazingClusterPlayer"] = 3000,   // Ember Fusillade's action (ActionType 651)
        ["ScatteringCalamityPlayer"] = 3000,   // Metadata/Projectiles/ScatteringDevastation
        ["ShardOfWinterPlayer"] = 3000,        // Metadata/Projectiles/WinterFusillade
        ["CoilingBoltsPlayer"] = 3800,         // Metadata/Projectiles/WitchboltPhysical
        ["BallLightningPlayer"] = 400,         // Metadata/Projectiles/BallLightningPlayer
        ["BonestormPlayer"] = 2700,            // Metadata/Projectiles/BoneSpikePlayer
        ["FireboltPlayer"] = 1040,             // Metadata/Projectiles/Fireball (SkillArtVariations firebolt)
        ["FrostDartsPlayer"] = 2000,           // Metadata/Projectiles/FrostDarts
        ["EssenceDrainPlayer"] = 1125,         // Metadata/Projectiles/Siphon (SkillArtVariations essence_drain)
        // Attack gems (InstanceSessionPoe2.Attacks.cs).
        ["LightningArrowPlayer"] = 5400,       // Metadata/Projectiles/LightningArrow
        ["PoisonBurstArrowPlayer"] = 3260,     // Metadata/Projectiles/PoisonBurstArrow
        ["LightningSpearPlayer"] = 3000,       // Metadata/Projectiles/LightningBurstSpear (SkillArtVariations lightning_spear)
        ["ExplosiveGrenadePlayer"] = 800,      // Metadata/Projectiles/ExplosiveGrenade
        ["FlashGrenadePlayer"] = 800,          // Metadata/Projectiles/FlashGrenade
        ["StormcallerArrowPlayer"] = 5400,     // Metadata/Projectiles/ShockingArrow (SkillArtVariations stormcaller_arrow)
        ["SnipePlayer"] = 3260,                // Metadata/Projectiles/ChannelledSnipeDefaultProjectile (snipe)
        ["FreezingSalvoPlayer"] = 750,         // Metadata/Projectiles/FreezingSalvo (freezing_salvo)
        ["TwisterPlayer"] = 750,               // Metadata/Projectiles/Twister (twister)
        ["ExplosiveSpearPlayer"] = 3000,       // Metadata/Projectiles/RemoteSpear (explosive_spear)
        ["GlacialLancePlayer"] = 3250,         // Metadata/Projectiles/glacial_lance (glacial_lance)
        ["SpearThrowPlayer"] = 3700,           // Metadata/Projectiles/IceSpear (player_ranged_spear)
        ["WhirlwindLancePlayer"] = 3000,       // Metadata/Projectiles/WindstormLance (whirlwind_lance)
        ["StormLancePlayer"] = 3000,           // Metadata/Projectiles/OverchargedSpear (storm_lance)
        ["MeleeBowPlayer"] = 3260,             // Metadata/Projectiles/DefaultArrow (default_ranged)
        ["MeleeCrossbowPlayer"] = 6000,        // Metadata/Projectiles/PowerShotDefaultBolt (power_shot)
        ["IceShotPlayer"] = 3260,              // Metadata/Projectiles/IceShot (ice_shot)
        ["ElectrocutingArrowPlayer"] = 5400,   // Metadata/Projectiles/ElectrocutingArrow (electrocuting_arrow)
        ["GasArrowPlayer"] = 3260,             // Metadata/Projectiles/GasCloudArrow (gas_arrow)
        ["ToxicGrowthPlayer"] = 3260,          // Metadata/Projectiles/PoisonbloomArrow (toxic_growth)
        ["PhantasmalArrowPlayer"] = 5400,      // Metadata/Projectiles/ShockingArrow (stormcaller_arrow)
        ["ShockchainArrowPlayer"] = 3260,      // Metadata/Projectiles/TrickShot (shockchain_arrow)
        ["PerfectSquallPlayer"] = 3260,        // Metadata/Projectiles/WindripperArrow (perfect_squall)
        ["SpiralVolleyPlayer"] = 3260,         // Metadata/Projectiles/SpiralVolley (spiral_volley)
        ["MagneticSalvoPlayer"] = 750,         // Metadata/Projectiles/MagneticSalvo (magnetic_salvo)
        ["OilGrenadePlayer"] = 800,            // Metadata/Projectiles/OilGrenade (oil_grenade)
        ["ToxicGrenadePlayer"] = 800,          // Metadata/Projectiles/ToxicGrenade (toxic_grenade)
        ["ShockGrenadePlayer"] = 800,          // Metadata/Projectiles/ShockGrenade (shock_grenade)
        ["SulphiteGrenadePlayer"] = 800,       // Metadata/Projectiles/ShockGrenadeSulphite (sulphite_grenade)
        ["ClusterGrenadePlayer"] = 800,        // Metadata/Projectiles/ClusterGrenade (cluster_grenade)
        ["MeleeGrenadeLauncherPlayer"] = 800,  // Metadata/Projectiles/ClusterGrenade (player_melee_grenade_launcher)
        ["RollingMagmaPlayer"] = 750,          // Metadata/Projectiles/FireMortar (rolling_magma)
        ["MoltenBlastPlayer"] = 1600,          // Metadata/Projectiles/MoltenBlast (molten_blast)
        ["MoltenBlastSecondaryPlayer"] = 1000, // Metadata/Projectiles/MoltenBlastSecondary, its shrapnel
        ["OilBarragePlayer"] = 1500,           // Metadata/Projectiles/ElectricSpitPlayer (electric_spit)
        ["ShieldThrowPlayer"] = 1900,          // Metadata/Projectiles/ShieldThrowShieldRig (shield_throw)
        ["NightfallSoaringMidnightPlayer"] = 1200, // Metadata/Projectiles/NightfallShieldProjectile (nightfall_soaring_midnight)
        ["ExplosiveConcoctionPlayer"] = 1200,  // Metadata/Projectiles/IgnitingFlaskProjectile (explosive_concoction)
        ["FulminatingConcoctionPlayer"] = 1200,// Metadata/Projectiles/IgnitingFlaskProjectile (fulminating_concoction)
        ["ShatteringConcoctionPlayer"] = 1200, // Metadata/Projectiles/IgnitingFlaskProjectile (shattering_concoction)
        ["AcidicConcoctionPlayer"] = 1200,     // Metadata/Projectiles/IgnitingFlaskProjectile (acidic_concoction)
        ["BleedingConcoctionPlayer"] = 1200,   // Metadata/Projectiles/IgnitingFlaskProjectile (bleeding_concoction)
        ["EtherealKnivesPlayer"] = 1850,       // Metadata/Projectiles/EtherealKnives (ethereal_knives)
        ["PestilentVolleyPlayer"] = 2000,      // Metadata/Projectiles/PestilentVolley (pestilent_volley)
        ["WhirlingBladesPlayer"] = 1850,       // Metadata/Projectiles/WhirlingBlades (whirling_blades)
        ["CobraLashPlayer"] = 2800,            // Metadata/Projectiles/CobraLash (cobra_lash)
        // The rest of the player's effects that fire one, by the same three tables of build 27491293. Without them they flew at the fallback.
        ["FallingThunderPlayer"] = 1600,   // LightningSlash (falling_thunder)
        ["ArcPlayer"] = 4250,   // ProjectileArcProjectile (projectile_arc)
        ["LightningTendrilsPlayer"] = 4250,   // ProjectileArcProjectile (lightning_tendrils)
        ["RingOfBladesPlayer"] = 1600,   // RingOfBladeProjectile (ring_of_blades)
        ["VolcanoPlayer"] = 500,   // VolcanoProjectile (volcano)
        ["DeathBlastPlayer"] = 7200,   // DeathBlastBolt (death_blast)
        ["DetonatingArrowPlayer"] = 4000,   // DetonatingArrowDefault: by its name, no art variation has it
        ["SpinningThrowPlayer"] = 1800,   // SpinningThrowRight1H, by its name
        ["SpiralThrowPlayer"] = 1800,   // SpiralThrowRight1H, by its name
        ["EscapeShotPlayer"] = 3000,   // EscapeShot (escape_shot)
        ["RainOfArrowsPlayer"] = 3260,   // RainOfArrows (rain_of_arrows_new)
        ["LightningRodPlayer"] = 3260,   // LightningRodRainArrow (lightning_rod)
        ["VineArrowPlayer"] = 3260,   // PoisonVineArrow (vine_arrow)
        ["TornadoShotPlayer"] = 2173,   // TornadoShotArrow (tornado_shot_bow)
        ["BlazingVortexPlayer"] = 2173,   // FireTornadoShotArrow (blazing_vortex_bow)
        ["ArohonguiBloodMoonPlayer"] = 3000,   // ArohonguiBloodMoon
        ["ChargedSlashPlayer"] = 4250,   // LightningAssaultArcProjectile (charged_slash)
        ["ChargedArcBoltsPlayer"] = 4250,   // ChargedBladeBoltArcProjectile (charged_arc_bolts)
        ["BrinerotArcingLightningPlayer"] = 4250,   // ProjectileArcProjectile (projectile_arc)
        ["TriggeredDeadlyCurrentPlayer"] = 4250,   // TriggeredDeadlyCurrent
        ["TriggeredDeadlyCurrentAttackPlayer"] = 4250,   // TriggeredDeadlyCurrent
        ["ReleaseDartsPlayer"] = 2000,   // DartTrapDart (release_darts)
        ["MaligarosPerfectionPlayer"] = 2500,   // MaligarosPerfection
        ["SeethingMetalProjectilePlayer"] = 2600,   // SwordAssaultOne (seething_metal)
        ["BloodstalkerProjectilePlayer"] = 3200,   // Bloodstalker
        ["StaggeringPalmProjectilePlayer"] = 3150,   // WindPalmProjectile (wind_palm_projectile)
        ["TriggeredRuneforgedBladesPlayer"] = 2750,   // RuneForgedBlade
        ["TriggeredLundarasGalePlayer"] = 750,   // Twister (hurricane)
        ["ArtilleryBallistaProjectilePlayer"] = 3260,   // RipwireBolt (ripwire_arrow)
        ["SiegeBallistaProjectilePlayer"] = 2000,   // ArtilleryBallistaBolt (artillery_ballista_projectile)
        ["IceFragmentsPlayer"] = 320,   // BallisticIceChunk (ballistic_ice_chunk)
        ["TriggeredIceFragmentsOnHitPlayer"] = 320,   // BallisticIceChunk (ballistic_ice_chunk)
        ["FragmentsOfThePastFragmentPlayer"] = 320,   // BallisticIceChunk (ballistic_ice_chunk)
        ["AscendancyFragmentsOfThePastFragmentPlayer"] = 320,   // BallisticIceChunk (ballistic_ice_chunk)
        ["EscapeShotIceFragmentPlayer"] = 320,   // BallisticIceChunk (ballistic_ice_chunk)
        ["IceTippedArrowsIceFragmentPlayer"] = 320,   // BallisticIceChunk (ballistic_ice_chunk)
        ["TriggeredSupportFrozenSpiteIceFragmentPlayer"] = 320,   // BallisticIceChunk (ballistic_ice_chunk)
        ["TriggeredSupportSplinteringIceIceFragmentSpellPlayer"] = 320,   // BallisticIceChunk (ballistic_ice_chunk)
        ["TriggeredSupportSplinteringIceIceFragmentAttackPlayer"] = 320,   // BallisticIceChunk (ballistic_ice_chunk)
        ["TriggeredBloodMoonCrystalPlayer"] = 320,   // HaemocrystalFragment
        ["TriggeredHaemocrystalsPlayer"] = 320,   // HaemocrystalFragment
        ["BallisticFleshChunkPlayer"] = 320,   // BallisticFleshChunk (ballistic_flesh_chunks)
        ["TriggeredFleshChunksOnKillPlayer"] = 320,   // BallisticFleshChunk (ballistic_flesh_chunks)
        ["TriggeredSupportGougePlayer"] = 320,   // BallisticFleshChunk (ballistic_flesh_chunks)
        ["TriggeredSupportDismemberPlayer"] = 320,   // BallisticFleshChunk (ballistic_flesh_chunks)
        ["TriggeredMoltenShowerPlayer"] = 400,   // VolcanicEruptionProjectile
        ["TriggeredVolcanicEruptionPlayer"] = 400,   // VolcanicEruptionProjectile
        ["AncestralCryProjectilePlayer"] = 400,   // volcanic_eruption_mortar (ancestral_cry)
        ["TriggeredCaltropsPlayer"] = 400,   // Caltrop
        ["TriggeredTrailOfCaltropsPlayer"] = 400,   // CaltropFast
        ["ClusterTrapPlayer"] = 450,   // ClusterTrapBomblets
        ["TriggeredExplosiveRetreatPlayer"] = 450,   // DestructiveEscapeBomblets (destructive_escape)
        ["ArmourPiercingBoltsPlayer"] = 3250,   // ArmourPiercingBoltRapidShot
        ["ExplosiveShotPlayer"] = 2340,   // IncendiaryBoltPowerShot
        ["FragmentationRoundsPlayer"] = 4000,   // ArmourPiercingBoltBurstShot
        ["GalvanicRoundsPlayer"] = 3500,   // StormblastBoltRapidShot
        ["GlacialBoltPlayer"] = 4000,   // FreezingBoltPowerShot
        ["HailstormRoundsPlayer"] = 1400,   // FreezingBoltSiegeCascade
        ["HighVelocityRoundsPlayer"] = 4200,   // ArmourPiercingBoltPowerShot
        ["IceShardsPlayer"] = 2925,   // FreezingBoltRapidShot
        ["IncendiaryShotPlayer"] = 3420,   // IncendiaryBoltBurstShot
        ["PermafrostBoltsPlayer"] = 2800,   // FreezingBoltBurstShot
        ["PlasmaBlastPlayer"] = 7200,   // StormblastBoltPowerShot
        ["RapidShotPlayer"] = 3250,   // IncendiaryBoltRapidShot
        ["ShockburstShardsPlayer"] = 5000,   // StormblastBoltBurstShot
        ["SiegeCascadePlayer"] = 2000,   // IncendiaryBoltSiegeCascade
        ["StormblastBoltsPlayer"] = 2000,   // StormblastBoltSiegeCascade
    };

    /// <summary>A projectile speed for the spells not in <see cref="ProjectileSpeeds"/> (world units per second; ours).</summary>
    public const int DefaultProjectileSpeed = 1500;

    /// <summary>A Projectiles.datc64 row's collision values: CollisionRadius (+0x3d, the projectile's Positioned
    /// object_size, written by the clone 0x141b2bcf2), UseTargetLocation (+0x3c, the action's vtable +0xa88,
    /// 0x141b22010: a fan aims at the target's distance instead of 150 units) and CollisionCandidateRadius (+0x5b: the
    /// width of the release's corridor for a skill that checks for targets between the caster and the spawn,
    /// 0x141b1a4b5).</summary>
    public sealed record ProjectileRow(string Id, int CollisionRadius, bool UseTargetLocation, int CandidateRadius);

    /// <summary>
    /// The Projectiles row a player skill fires (as <see cref="ProjectileSpeeds"/>). The client does not find it by name:
    /// the projectile action's vtable +0x888 (0x141b18ad0, 197 of the 1,213 action vtables) asks +0x880 for a class's
    /// own Projectiles Id (113 of them return none) and otherwise 0x14198c3c0 → 0x141f24500 ("GetProjectileArtVariation"
    /// over "Projectiles"), which reads the skill's SkillArtVariations row (by its ActiveSkills row) → ProjectileArt
    /// (ProjectilesArtVariations rows of the art variation, 0 without a microtransaction) → Projectiles; the result goes
    /// to the action's +0x498 (0x141b2fda1). The values below are each skill's first variant-0 row there (Steam build
    /// 26744644 data): Fireball fires GreaterFireball (not the row named Fireball, which is Firebolt's), Lightning Spear
    /// LightningBurstSpear (not LightningSpear), Essence Drain Siphon, Stormcaller Arrow ShockingArrow, Snipe
    /// ChannelledSnipeDefaultProjectile.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, ProjectileRow> ProjectileRows = new Dictionary<string, ProjectileRow>
    {
        ["SparkPlayer"] = new("Metadata/Projectiles/Spark", 1, true, 2),                    // row 17
        ["UniqueEarthboundTriggeredSparkPlayer"] = new("Metadata/Projectiles/Spark", 1, true, 2),
        ["WeaponGrantedChaosboltPlayer"] = new("Metadata/Projectiles/WandProjectileChaosbolt", 2, false, 2), // row 1684 of 1.0, art variation chaosbolt
        ["FireballPlayer"] = new("Metadata/Projectiles/GreaterFireball", 2, false, 2),      // SkillArtVariations fireball
        ["FireboltPlayer"] = new("Metadata/Projectiles/Fireball", 2, false, 2),             // row 0, firebolt
        ["FrostboltPlayer"] = new("Metadata/Projectiles/GreaterFrostbolt", 2, false, 4),    // row 1718 of 1.0, as those below
        ["SoulrendPlayer"] = new("Metadata/Projectiles/Soulrend", 2, false, 2),             // row 654
        ["EyeOfWinterPlayer"] = new("Metadata/Projectiles/FrozenSphere", 2, false, 2),      // row 1203
        ["FreezingShardsPlayer"] = new("Metadata/Projectiles/FreezingShards", 2, false, 2), // row 1722
        ["EmberFusilladePlayer"] = new("Metadata/Projectiles/BlazingCluster", 2, false, 2), // row 1796
        ["UniqueDuskVigilTriggeredBlazingClusterPlayer"] = new("Metadata/Projectiles/BlazingCluster", 2, false, 2),
        ["ScatteringCalamityPlayer"] = new("Metadata/Projectiles/ScatteringDevastation", 2, false, 2), // row 1800
        ["ShardOfWinterPlayer"] = new("Metadata/Projectiles/WinterFusillade", 2, false, 2), // row 1797
        ["CoilingBoltsPlayer"] = new("Metadata/Projectiles/WitchboltPhysical", 2, false, 2), // row 1685
        ["BallLightningPlayer"] = new("Metadata/Projectiles/BallLightningPlayer", 2, false, 2), // row 111
        ["BonestormPlayer"] = new("Metadata/Projectiles/BoneSpikePlayer", 2, false, 2),     // row 1667
        ["FrostDartsPlayer"] = new("Metadata/Projectiles/FrostDarts", 2, false, 2),         // row 1961
        ["EssenceDrainPlayer"] = new("Metadata/Projectiles/Siphon", 2, false, 2),           // row 177, essence_drain
        // Attack gems (the attacks' release, InstanceSessionPoe2.Attacks.cs).
        ["LightningArrowPlayer"] = new("Metadata/Projectiles/LightningArrow", 1, false, 1),       // row 73
        ["PoisonBurstArrowPlayer"] = new("Metadata/Projectiles/PoisonBurstArrow", 1, false, 1),   // row 1676
        ["LightningSpearPlayer"] = new("Metadata/Projectiles/LightningBurstSpear", 3, false, 3),  // row 1312, lightning_spear
        ["ExplosiveGrenadePlayer"] = new("Metadata/Projectiles/ExplosiveGrenade", 2, false, 2),   // row 1608
        ["FlashGrenadePlayer"] = new("Metadata/Projectiles/FlashGrenade", 2, false, 2),           // row 1613
        ["StormcallerArrowPlayer"] = new("Metadata/Projectiles/ShockingArrow", 1, false, 1),      // stormcaller_arrow
        ["SnipePlayer"] = new("Metadata/Projectiles/ChannelledSnipeDefaultProjectile", 1, false, 1), // row 884, snipe
        ["FreezingSalvoPlayer"] = new("Metadata/Projectiles/FreezingSalvo", 2, true, 2),          // freezing_salvo
        ["TwisterPlayer"] = new("Metadata/Projectiles/Twister", 1, false, 2),                     // twister
        ["ExplosiveSpearPlayer"] = new("Metadata/Projectiles/RemoteSpear", 2, true, 2),           // explosive_spear
        ["GlacialLancePlayer"] = new("Metadata/Projectiles/glacial_lance", 2, false, 2),           // glacial_lance
        ["SpearThrowPlayer"] = new("Metadata/Projectiles/IceSpear", 2, false, 2),                  // player_ranged_spear
        ["WhirlwindLancePlayer"] = new("Metadata/Projectiles/WindstormLance", 3, false, 3),        // whirlwind_lance
        ["StormLancePlayer"] = new("Metadata/Projectiles/OverchargedSpear", 2, true, 2),           // storm_lance
        ["MeleeBowPlayer"] = new("Metadata/Projectiles/DefaultArrow", 1, false, 1),                // default_ranged
        ["MeleeCrossbowPlayer"] = new("Metadata/Projectiles/PowerShotDefaultBolt", 0, false, 1),   // row 1097, power_shot
        ["IceShotPlayer"] = new("Metadata/Projectiles/IceShot", 1, false, 1),                      // ice_shot
        ["ElectrocutingArrowPlayer"] = new("Metadata/Projectiles/ElectrocutingArrow", 1, false, 1),// electrocuting_arrow
        ["GasArrowPlayer"] = new("Metadata/Projectiles/GasCloudArrow", 1, true, 1),                // gas_arrow
        ["ToxicGrowthPlayer"] = new("Metadata/Projectiles/PoisonbloomArrow", 1, true, 1),          // toxic_growth
        ["PhantasmalArrowPlayer"] = new("Metadata/Projectiles/ShockingArrow", 1, false, 1),        // stormcaller_arrow
        ["ShockchainArrowPlayer"] = new("Metadata/Projectiles/TrickShot", 2, false, 2),            // shockchain_arrow
        ["PerfectSquallPlayer"] = new("Metadata/Projectiles/WindripperArrow", 1, false, 1),        // perfect_squall
        ["SpiralVolleyPlayer"] = new("Metadata/Projectiles/SpiralVolley", 1, false, 1),            // spiral_volley
        ["MagneticSalvoPlayer"] = new("Metadata/Projectiles/MagneticSalvo", 2, true, 2),           // magnetic_salvo
        ["OilGrenadePlayer"] = new("Metadata/Projectiles/OilGrenade", 2, false, 2),                // oil_grenade
        ["ToxicGrenadePlayer"] = new("Metadata/Projectiles/ToxicGrenade", 2, false, 2),            // toxic_grenade
        ["ShockGrenadePlayer"] = new("Metadata/Projectiles/ShockGrenade", 2, false, 2),            // shock_grenade
        ["SulphiteGrenadePlayer"] = new("Metadata/Projectiles/ShockGrenadeSulphite", 2, false, 2), // sulphite_grenade
        ["ClusterGrenadePlayer"] = new("Metadata/Projectiles/ClusterGrenade", 2, false, 2),        // cluster_grenade
        ["MeleeGrenadeLauncherPlayer"] = new("Metadata/Projectiles/ClusterGrenade", 2, false, 2),  // player_melee_grenade_launcher
        ["RollingMagmaPlayer"] = new("Metadata/Projectiles/FireMortar", 2, true, 2),               // rolling_magma
        ["MoltenBlastPlayer"] = new("Metadata/Projectiles/MoltenBlast", 2, true, 3),               // molten_blast
        ["OilBarragePlayer"] = new("Metadata/Projectiles/ElectricSpitPlayer", 2, true, 2),         // electric_spit
        ["ShieldThrowPlayer"] = new("Metadata/Projectiles/ShieldThrowShieldRig", 2, false, 4),     // shield_throw
        ["NightfallSoaringMidnightPlayer"] = new("Metadata/Projectiles/NightfallShieldProjectile", 2, false, 8), // row 2107, nightfall_soaring_midnight
        ["ExplosiveConcoctionPlayer"] = new("Metadata/Projectiles/IgnitingFlaskProjectile", 2, true, 2),// explosive_concoction
        ["FulminatingConcoctionPlayer"] = new("Metadata/Projectiles/IgnitingFlaskProjectile", 2, true, 2),// fulminating_concoction
        ["ShatteringConcoctionPlayer"] = new("Metadata/Projectiles/IgnitingFlaskProjectile", 2, true, 2),// shattering_concoction
        ["AcidicConcoctionPlayer"] = new("Metadata/Projectiles/IgnitingFlaskProjectile", 2, true, 2),// acidic_concoction
        ["BleedingConcoctionPlayer"] = new("Metadata/Projectiles/IgnitingFlaskProjectile", 2, true, 2),// bleeding_concoction
        ["EtherealKnivesPlayer"] = new("Metadata/Projectiles/EtherealKnives", 0, false, 1),        // ethereal_knives
        ["PestilentVolleyPlayer"] = new("Metadata/Projectiles/PestilentVolley", 2, false, 2),      // pestilent_volley
        ["WhirlingBladesPlayer"] = new("Metadata/Projectiles/WhirlingBlades", 0, false, 1),        // whirling_blades
        ["CobraLashPlayer"] = new("Metadata/Projectiles/CobraLash", 2, false, 2),                  // cobra_lash
    };

    /// <summary>The collision radius of a projectile whose Projectiles row is not known: the object_size of
    /// Metadata/Projectiles/Projectile.ot (Positioned, 1), which every player projectile row inherits; the row's own
    /// CollisionRadius replaces it on the client, so for these spells it is not derived.</summary>
    public const int BaseProjectileCollisionRadius = 1;

    /// <summary>How far a projectile without projectile_maximum_range_override flies and a chain looks for its first monster
    /// (cells; ours).</summary>
    public const int DefaultRange = 70;

    /// <summary>The range of a spell's action in cells before spell_maximum_action_distance_+% (1.0's action vtable +0x840,
    /// 0x1415ddf90, returns 0x78).</summary>
    public const int ActionRange = 120;

    /// <summary>Spark, and the one that Earthbound triggers.</summary>
    public static bool IsSpark(string effectId) => effectId is "SparkPlayer" or "UniqueEarthboundTriggeredSparkPlayer";

    public static bool IsInfused(string partId) => partId.Contains("Infus", StringComparison.Ordinal);

    /// <summary>Explosions, secondary projectiles, ground effects and infused variants: parts that follow the main hit.</summary>
    public static bool IsSidePart(string partId) => IsInfused(partId) || partId.Contains("Explosion", StringComparison.Ordinal)
        || partId.Contains("Explode", StringComparison.Ordinal) || partId.Contains("Secondary", StringComparison.Ordinal)
        || partId.Contains("Ground", StringComparison.Ordinal) || partId.Contains("Dot", StringComparison.Ordinal)
        || partId.Contains("Mortar", StringComparison.Ordinal) || partId.Contains("Aura", StringComparison.Ordinal)
        || partId.Contains("Buff", StringComparison.Ordinal) || partId.Contains("Lingering", StringComparison.Ordinal);

    /// <summary>How a spell plays: <see cref="KindOverrides"/>, else from its types (Channel, a projectile, Chains,
    /// Nova, Orb, Storm, Wall, Area); <see cref="SpellKind.None"/> for buffs, curses, minions and spells without damage.</summary>
    public static SpellKind KindOf(string effectId, IReadOnlySet<string> types, IReadOnlyList<SpellPayload> parts)
    {
        if (KindOverrides.TryGetValue(effectId, out var kind)) return kind;
        if (!parts.Any(p => p.Damaging && !IsInfused(p.Id))) return SpellKind.None;
        if (types.Contains("Minion") || types.Contains("AppliesCurse") || types.Contains("Buff") || types.Contains("Triggered")) return SpellKind.None;
        if (types.Contains("Channel")) return SpellKind.Channel;
        if (types.Contains("Projectile") && parts[0].Has("base_is_projectile")) return SpellKind.Projectile;
        if (types.Contains("Chains")) return SpellKind.Chain;
        if (types.Contains("Nova")) return SpellKind.Nova;
        if (types.Contains("Orb")) return SpellKind.Orb;
        if (types.Contains("Storm")) return SpellKind.Storm;
        if (types.Contains("Wall")) return SpellKind.Ground;
        if (types.Contains("Area")) return SpellKind.Area;
        // A damaging spell of no shape strikes the monster aimed at (Power Siphon): a chain without jumps.
        // (ActiveSkillType "Damage" is "Hit" on 1.0.)
        return types.Contains("Damage") || types.Contains("Hit") ? SpellKind.Chain : SpellKind.None;
    }

    /// <summary>The spell of a granted effect at a gem level's values (gems.json, K0's <see cref="Poe2Gems.Effect.Sets"/>
    /// and <see cref="Poe2Gems.Combat.Sets"/>), or null when the effect is no spell or has no stat sets.
    /// <paramref name="any"/>: also one that is neither a spell nor an attack, as many of the skills that a support triggers, or a buff with secondary damage of its own (Radiance).</summary>
    public static SpellDef? Resolve(Poe2Gems.Effect effect, Poe2Gems.Combat? combat, bool any = false)
    {
        if (!any && !effect.Is("Spell") || effect.Sets is not { Count: > 0 } sets) return null;
        var parts = new List<SpellPayload>();
        int main = combat?.Sets?.FirstOrDefault(s => s.Set == 0)?.SpellCritical ?? 0;
        for (int i = 0; i < sets.Count; i++)
        {
            var level = combat?.Sets?.FirstOrDefault(s => s.Set == i);
            parts.Add(Payload(sets[i].Id, effect.FlagsOf(i), effect.StatsOf(combat, i),
                level?.Damage ?? new Dictionary<string, (int Min, int Max)>(), level?.Dot ?? new Dictionary<string, int>()) with
                // The client adds a further set's chance to the main one's (0x1421cb71e, 0x142b74d50), whatever the set ignores.
                { Critical = i == 0 ? main : Math.Max(0, main + (level?.SpellCritical ?? 0)) });
        }
        var types = (effect.Types ?? []).ToHashSet();
        return new SpellDef(effect.Id, KindOf(effect.Id, types, parts), types, effect.CastMs, combat?.CooldownMs ?? 0, combat?.Uses ?? 0, parts);
    }

    /// <summary>The spell of a gem at a level (<see cref="Resolve(Poe2Gems.Effect, Poe2Gems.Combat?)"/>).</summary>
    public static SpellDef? Resolve(Poe2Gems.Gem gem, int level) => Resolve(gem.Effect, gem.At(level)?.Combat);

    static readonly (string Name, Poe2DamageType Type)[] TypeNames =
        [("physical", Poe2DamageType.Physical), ("fire", Poe2DamageType.Fire), ("cold", Poe2DamageType.Cold), ("lightning", Poe2DamageType.Lightning), ("chaos", Poe2DamageType.Chaos)];

    /// <summary>A part's values: its hit from the level's resolved damage by element (physical, fire, cold, lightning,
    /// chaos: [min, max]) and its damage over time by element (per minute; per second here).</summary>
    public static SpellPayload Payload(string id, IReadOnlySet<string> flags, IReadOnlyDictionary<string, int> stats,
        IReadOnlyDictionary<string, (int Min, int Max)> damage, IReadOnlyDictionary<string, int> dot)
    {
        var hit = new List<SpellDamage>();
        var dots = new List<(Poe2DamageType, double)>();
        foreach (var (name, type) in TypeNames)
        {
            if (damage.TryGetValue(name, out var d) && d.Max > 0) hit.Add(new(type, d.Min, Math.Max(d.Min, d.Max)));
            if (dot.TryGetValue(name, out int perMinute) && perMinute > 0) dots.Add((type, perMinute / 60.0));
        }
        if (flags.Contains("base_deal_no_damage")) hit.Clear();
        return new SpellPayload(id, flags, stats, hit, dots);
    }
}
