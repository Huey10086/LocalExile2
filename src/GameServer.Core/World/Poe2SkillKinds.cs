namespace GameServer.Core.World;

/// <summary>
/// What the server does with the minion, curse, mark, offering, persistent and warcry skill gems (PORTING-POE2.md, wave
/// 57; InstanceSessionPoe2.MinionSkills.cs, .Curses.cs, .Buffs.cs), by GrantedEffects Id. The game data gives the
/// numbers (gems.json "stats", "reservation", "minionLevel" ...); which monster variety a skill summons is ours: the
/// stat set names only a display_minion_monster_type, whose table (DisplayMinionMonsterType) is empty on build 26744644,
/// so the variety is the MonsterVarieties row whose Id and Name match the skill (".../PlayerSummoned/...").
/// Unearth keeps its own path (InstanceSessionPoe2.Minions.cs).
/// </summary>
public static class Poe2SkillKinds
{
    public enum Kind
    {
        None,
        /// <summary>Raises a short-lived minion from a corpse (Raise Zombie).</summary>
        CorpseMinion,
        /// <summary>Persistent, reserves Spirit: its minions stay, and come back after minion_base_resummon_time_ms when
        /// they die; a use commands them (the skeletons, Summon Infernal Hound).</summary>
        PersistentMinion,
        /// <summary>Persistent: the player's fire spells summon short-lived Raging Spirits.</summary>
        RagingSpirits,
        /// <summary>Places a totem that uses its own skill from where it stands (Shockwave Totem).</summary>
        Totem,
        /// <summary>Impales one of the player's skeletons for a minion (or player) buff (Bone, Pain, Soul Offering).</summary>
        Offering,
        /// <summary>A corpse explodes (Detonate Dead).</summary>
        DetonateDead,
        /// <summary>An area curse on the monsters after its delay (Vulnerability, Enfeeble, Temporal Chains ...).</summary>
        Curse,
        /// <summary>A Rare Beast engulfed, to be caught when it dies (InstanceSessionPoe2.TameBeast.cs).</summary>
        Tame,
        /// <summary>A corpse's monster bound into the gem (InstanceSessionPoe2.BindSpectre.cs).</summary>
        BindSpectre,
        /// <summary>One target marked (Sniper's Mark, Freezing Mark ...).</summary>
        Mark,
        /// <summary>Persistent, reserves Spirit: a buff on the player while active (the heralds, Archmage, Blink ...).</summary>
        Persistent,
        /// <summary>A warcry round the player (Infernal Cry, Seismic Cry ...).</summary>
        Warcry,
        /// <summary>Lets the next bow or spear projectile attack repeat (Barrage; InstanceSessionPoe2.Barrage.cs).</summary>
        EmpowerRepeats,
        /// <summary>Sets off every armed trap of the player's (Detonate; InstanceSessionPoe2.TrapSkills.cs).</summary>
        DetonateTraps,
        /// <summary>More traps for a time (Contingency Plan; InstanceSessionPoe2.TrapSkills.cs).</summary>
        ContingencyPlan,
        /// <summary>Reloads every crossbow clip and empowers its bolts (Emergency Reload; InstanceSessionPoe2.EmergencyReload.cs).</summary>
        ReloadAll,
    }

    /// <summary>Elements, as a hit's or a curse's flags.</summary>
    [Flags]
    public enum Element { None = 0, Physical = 1, Fire = 2, Cold = 4, Lightning = 8, Chaos = 16, Elemental = Fire | Cold | Lightning }

    /// <param name="Variety">The MonsterVarieties Id of the minion it summons.</param>
    /// <param name="Buff">The BuffDefinitions Id the client shows for it (on the monster for a curse or mark, on the
    /// player or the minions otherwise), when there is one.</param>
    /// <param name="EmpowersAnyAttack">A warcry whose text says it empowers "Attacks", not melee attacks only.</param>
    /// <param name="Elements">A minion's hits' elements (a Skeletal Arsonist's fire bomb).</param>
    public sealed record Info(Kind Kind, string? Variety = null, string? Buff = null, Element Elements = Element.Physical,
        bool EmpowersAnyAttack = false)
    {
        /// <summary>The skill (GrantedEffects Id) a ballista totem fires.</summary>
        public string? Shot { get; init; }

        /// <summary>A totem that uses skills of the player's: its own shot or what is in its sockets.</summary>
        public bool Ballista { get; init; }
    }

    /// <summary>The variety both ballistas raise.</summary>
    public const string UpwardBallista = "Metadata/Monsters/Totems/UpwardBallista";

    /// <summary>The one companion that "does not count toward your Companion limit".</summary>
    public const string ManifestedWeapon = "Metadata/Monsters/AnimatedItem/AnimatedWeaponPlayerSummoned";   // the variety of Manifest Weapon
    public const string WildProtector = "WildProtectorPlayer", ManifestWeapon = "ManifestWeaponPlayer", DemonMagus = "DemonMagusPlayer", KeeperOfTheFlame = "ChayulaClonePlayer";

    /// <summary>The Tactician's artillery and the variety of its one squad (InstanceSessionPoe2.SupportingFire.cs).</summary>
    public const string SupportingFire = "SupportingFirePlayer", ArtillerySquad = "Metadata/Monsters/Daemon/ArtilleryPlayer/SummonArtilleryDaemon";

    const string Skeletons = "Metadata/Monsters/Skeletons/PlayerSummoned/";

    /// <summary>The variety Raging Spirits summons (MonsterVarieties row 30).</summary>
    public const string RagingSpirit = "Metadata/Monsters/RagingSpirit/RagingSpiritPlayerSummoned", SpiritOfSolerai = "Metadata/Monsters/RagingSpirit/SpiritOfSoleraiPlayerSummoned";

    static readonly Dictionary<string, Info> ById = new(StringComparer.Ordinal)
    {
        ["RaiseZombiePlayer"] = new(Kind.CorpseMinion, "Metadata/Monsters/Zombies/PlayerSummoned/PlayerSummonedZombie_"),
        ["SummonSkeletalWarriorsPlayer"] = new(Kind.PersistentMinion, Skeletons + "SkeletonWarriorPlayerSummoned"),
        ["SummonSkeletalReaversPlayer"] = new(Kind.PersistentMinion, Skeletons + "SkeletonReaverPlayerSummoned"),
        ["SummonSkeletalBrutesPlayer"] = new(Kind.PersistentMinion, Skeletons + "SkeletonBrutePlayerSummoned_"),
        ["SummonSkeletalSnipersPlayer"] = new(Kind.PersistentMinion, Skeletons + "SkeletonArcherPlayerSummoned"),
        ["SummonSkeletalFrostMagesPlayer"] = new(Kind.PersistentMinion, Skeletons + "SkeletonFrostMagePlayerSummoned", Elements: Element.Cold),
        ["SummonSkeletalStormMagesPlayer"] = new(Kind.PersistentMinion, Skeletons + "SkeletonStormMagePlayerSummoned_", Elements: Element.Lightning),
        ["SummonSkeletalArsonistsPlayer"] = new(Kind.PersistentMinion, Skeletons + "SkeletonArsonistPlayerSummoned", Elements: Element.Fire),
        ["SummonSkeletalClericsPlayer"] = new(Kind.PersistentMinion, Skeletons + "SkeletonClericPlayerSummoned_"),
        ["SummonInfernalHoundPlayer"] = new(Kind.PersistentMinion, "Metadata/Monsters/Hellhound/HellhoundPlayerSummoned"),
        // Companions (InstanceSessionPoe2.Companions.cs). The variety is the one named as the skill, or as its MinionType. Not here: those
        // whose monster is made of something else (a mercenary, the player) and the Rhoa, which is ridden.
        ["SummonBeastPlayer"] = new(Kind.PersistentMinion),   // its monster is in the gem item (InstanceSessionPoe2.TameBeast.cs)
        ["SummonSpectrePlayer"] = new(Kind.PersistentMinion),   // as the beast's (InstanceSessionPoe2.BindSpectre.cs)
        ["BindSpectrePlayer"] = new(Kind.BindSpectre),
        ["TameBeastPlayer"] = new(Kind.Tame, Buff: "capture_beast"),
        ["SummonAzmerianWolfPlayer"] = new(Kind.PersistentMinion, "Metadata/Monsters/UniqueItemMonsters/AzmerianPackleader/PackleaderWolfMinion"),
        ["WolfPackPlayer"] = new(Kind.PersistentMinion, "Metadata/Monsters/Wolves/WolfCompanionPlayerSummoned"),
        ["HyenaCacklePlayer"] = new(Kind.PersistentMinion, "Metadata/Monsters/HyenaMonster/HyenaCompanionPlayerSummoned"),
        ["WerewolfPackPlayer"] = new(Kind.PersistentMinion, "Metadata/Monsters/Werewolves/WerewolfCompanionPlayerSummoned"),
        [WildProtector] = new(Kind.PersistentMinion, "Metadata/Monsters/CompanionBear/CompanionBearPlayerSummoned"),
        ["SummonMistRavenPlayer"] = new(Kind.PersistentMinion, "Metadata/Monsters/UniqueItemMonsters/MistRavenCompanion/MistRavenCompanion"),
        ["SummonSpiralingConspiracyPlayer"] = new(Kind.PersistentMinion, "Metadata/Monsters/Daemon/TangmazuRavensDaemon/TangmazuRavensDaemon"),   // InstanceSessionPoe2.RavenFlock.cs
        [SupportingFire] = new(Kind.PersistentMinion, ArtillerySquad),
        ["RhoaMountPlayer"] = new(Kind.PersistentMinion, "Metadata/Monsters/RhoaPlayerSummoned/RhoaPlayerSummoned"),   // beside the player; ridden: InstanceSessionPoe2.RhoaRide.cs
        [DemonMagus] = new(Kind.PersistentMinion, "Metadata/Monsters/Companions/DemonMagusPlayerSummoned"),   // InstanceSessionPoe2.DemonMagus.cs
        [KeeperOfTheFlame] = new(Kind.PersistentMinion, "Metadata/Monsters/SummonedChayulaClone"),   // the same
        [ManifestWeapon] = new(Kind.PersistentMinion, ManifestedWeapon),   // InstanceSessionPoe2.ManifestWeapon.cs
        [Poe2Squire.Effect] = new(Kind.PersistentMinion, Poe2Squire.Variety),   // InstanceSessionPoe2.Squire.cs
        ["RavenousSwarmPlayer"] = new(Kind.Persistent, "Metadata/Monsters/Daemon/RavenousSwarmPlayer/RavenousSwarmPlayerSummoned", Buff: "ravenous_swarm_reservation"),   // InstanceSessionPoe2.RavenousSwarm.cs
        ["RagingSpiritsPlayer"] = new(Kind.RagingSpirits, RagingSpirit, Elements: Element.Fire),
        // SkillTotemVariations' row for ActiveSkills shockwave_totem's SkillTotemId 5: MonsterVarieties row 1967.
        ["SummonMetaTotemSpellTotemPlayer"] = new(Kind.Totem, "Metadata/Monsters/Totems/SpellTotem"),
        ["AncestralWarriorTotemPlayer"] = new(Kind.Totem, "Metadata/Monsters/Totems/SlamTotem"),
        ["SummonWaterDjinnPlayer"] = new(Kind.PersistentMinion, "Metadata/Monsters/MarakethWaterDjinn/WaterDjinn", Elements: Element.Cold),
        ["SummonFireDjinnPlayer"] = new(Kind.PersistentMinion, "Metadata/Monsters/MarakethTimeDjinn/FireDjinn", Elements: Element.Fire),
        ["SummonSandDjinnPlayer"] = new(Kind.PersistentMinion, "Metadata/Monsters/MarakethSamdDjinn/SandDjinn"),
        // Its beetles come from corpses (InstanceSessionPoe2.Djinns.cs).
        ["CorpseBeetlesPlayer"] = new(Kind.Persistent, Buff: "corpse_beetles_buff"),

        ["IzarosPrototypePlayer"] = new(Kind.Totem, "Metadata/Monsters/Totems/ChargeDetonator"),   // SkillTotemVariations row 28
        ["ShockwaveTotemPlayer"] = new(Kind.Totem, "Metadata/Monsters/Totems/ShockwaveTotem"),
        // ActiveSkills dark_effigy's SkillTotemId 24: MonsterVarieties row 2017 (InstanceSessionPoe2.DarkEffigy.cs).
        ["DarkEffigyPlayer"] = new(Kind.Totem, "Metadata/Monsters/Totems/DarkEffigyTotem_", Elements: Element.Chaos),
        // ActiveSkills flame_effigy's SkillTotemId 25: MonsterVarieties row 2021.
        ["FlameEffigyPlayer"] = new(Kind.Totem, "Metadata/Monsters/Totems/FlameEffigyTotem", Elements: Element.Fire),
        // UpwardBallista's clips are both ballistas' (UpwardBallista.act: Melee, RipwireArrow), GrenadeTotem's model is CannonBallista.
        ["ArtilleryBallistaPlayer"] = new(Kind.Totem, UpwardBallista) { Ballista = true, Shot = "ArtilleryBallistaProjectilePlayer" },
        ["SiegeBallistaPlayer"] = new(Kind.Totem, UpwardBallista) { Ballista = true, Shot = "SiegeBallistaProjectilePlayer" },
        ["MetaMortarCannonPlayer"] = new(Kind.Totem, "Metadata/Monsters/Totems/GrenadeTotem") { Ballista = true },
        ["BoneOfferingPlayer"] = new(Kind.Offering, Buff: "bone_offering_hit_absorption"),
        ["PainOfferingPlayer"] = new(Kind.Offering, Buff: "pain_offering_buff"),
        ["SoulOfferingPlayer"] = new(Kind.Offering, Buff: "soul_offering"),
        ["DetonateDeadPlayer"] = new(Kind.DetonateDead, Elements: Element.Fire),
        ["VulnerabilityPlayer"] = new(Kind.Curse, Buff: "curse_vulnerability"),
        ["EnfeeblePlayer"] = new(Kind.Curse, Buff: "curse_enfeeble"),
        ["DespairPlayer"] = new(Kind.Curse, Buff: "curse_chaos_weakness"),
        ["DominatePlayer"] = new(Kind.Curse, Buff: "curse_dominate"),
        ["TemporalChainsPlayer"] = new(Kind.Curse, Buff: "curse_temporal_chains"),
        ["ElementalWeaknessPlayer"] = new(Kind.Curse, Buff: "curse_elemental_weakness"),
        ["ConductivityPlayer"] = new(Kind.Curse, Buff: "curse_lightning_weakness"),
        ["FlammabilityPlayer"] = new(Kind.Curse, Buff: "curse_fire_weakness"),
        ["HypothermiaPlayer"] = new(Kind.Curse, Buff: "curse_cold_weakness"),
        ["SnipersMarkPlayer"] = new(Kind.Mark, Buff: "snipers_mark"),
        ["FreezingMarkPlayer"] = new(Kind.Mark, Buff: "freezing_mark"),
        ["VoltaicMarkPlayer"] = new(Kind.Mark, Buff: "voltaic_mark"),
        ["BloodhoundsMarkPlayer"] = new(Kind.Mark, Buff: "hunters_mark"),
        ["AssassinsMarkPlayer"] = new(Kind.Mark, Buff: "assassins_mark"),
        ["WolfPounceMarkPlayer"] = new(Kind.Mark, Buff: "cross_slash_mark"),
        ["CadigansMasterworkPlayer"] = new(Kind.Persistent),
        ["HeraldOfAshPlayer"] = new(Kind.Persistent, Buff: "herald_of_ash", Elements: Element.Fire),
        ["HeraldOfIcePlayer"] = new(Kind.Persistent, Buff: "herald_of_ice"),
        ["HeraldOfThunderPlayer"] = new(Kind.Persistent, Buff: "herald_of_thunder"),
        ["HeraldOfPlaguePlayer"] = new(Kind.Persistent, Buff: "herald_of_agony_reservation"),
        ["HeraldOfBloodPlayer"] = new(Kind.Persistent, Buff: "herald_of_blood"),
        ["HeraldOfChayulaPlayer"] = new(Kind.Persistent, Buff: "herald_of_chayula"),
        ["WeaponmasterBloodLossReservationPlayer"] = new(Kind.Persistent, Buff: "weaponmaster_blood_loss_reservation"),
        ["UniqueHeraldOfAshPlayer"] = new(Kind.Persistent, Buff: "herald_of_ash", Elements: Element.Fire),
        ["UniqueHeraldOfIcePlayer"] = new(Kind.Persistent, Buff: "herald_of_ice"),
        ["UniqueHeraldOfThunderPlayer"] = new(Kind.Persistent, Buff: "herald_of_thunder"),
        ["UniqueAtziriHeraldPlayer"] = new(Kind.Persistent, Buff: "atziri_herald"),
        ["UniqueWitheringPresencePlayer"] = new(Kind.Persistent, Buff: "withering_presence_reservation"),
        ["SirensScalesPlayer"] = new(Kind.Persistent, Buff: "sirens_scales_reservation"),
        ["SerpentBearerPlayer"] = new(Kind.Persistent, Buff: "serpent_bearer_reservation"),
        ["StoneWardPlayer"] = new(Kind.Persistent, Buff: "stone_ward_reservation"),
        ["EnduringLegacyReservationPlayer"] = new(Kind.Persistent, Buff: "enduring_legacy_reservation"),
        ["IdleHandsPlayer"] = new(Kind.Persistent, Buff: "idle_hands_reservation"),
        ["RadiancePlayer"] = new(Kind.Persistent, Buff: "radiance"),
        ["CracklingPalmPlayer"] = new(Kind.Persistent, Buff: "thunderfist"),
        ["FlamewalkerPlayer"] = new(Kind.Persistent, Buff: "flamewalker_reservation"),
        ["FrostflameReservationPlayer"] = new(Kind.Persistent, Buff: "frostflame_reservation"),
        ["ArcticTombPlayer"] = new(Kind.Persistent, Buff: "arctic_tomb_reservation"),
        ["BastionOfLightPlayer"] = new(Kind.Persistent, Buff: "bastion_of_light_reservation"),
        ["ArchmagePlayer"] = new(Kind.Persistent, Buff: "archmage_reservation"),
        ["QueensProcessionReservationPlayer"] = new(Kind.Persistent, Buff: "queens_procession_reservation"),
        ["BlinkReservationPlayer"] = new(Kind.Persistent, Buff: "blink_reservation"),
        ["BlackPowderBlitzReservationPlayer"] = new(Kind.Persistent, Buff: "black_powder_blitz_reservation"),
        ["GhostDancePlayer"] = new(Kind.Persistent, Buff: "ghost_dance_reserve"),
        ["MetaMirageDeadeyePlayer"] = new(Kind.Persistent, Buff: "lingering_mirage_deadeye_reservation"),
        ["MetaDeadeyeMarksPlayer"] = new(Kind.Persistent, Buff: "ascendancy_deadeye_marks_reservation"),
        ["SpiritsOfSoleraiPlayer"] = new(Kind.Persistent, SpiritOfSolerai, Buff: "summon_spirits_of_solerai_buff", Elements: Element.Fire),
        ["TrailOfCaltropsPlayer"] = new(Kind.Persistent, Buff: "caltrops_on_dodge_reserve"),
        // The sceptres' auras (InstanceSessionPoe2.SceptreAuras.cs); the last three have no buff of their own in BuffDefinitions.
        ["PurityOfFirePlayer"] = new(Kind.Persistent, Buff: "player_aura_fire_resist"),
        ["PurityOfIcePlayer"] = new(Kind.Persistent, Buff: "player_aura_cold_resist"),
        ["PurityOfLightningPlayer"] = new(Kind.Persistent, Buff: "player_aura_lightning_resist"),
        ["ImpurityPlayer"] = new(Kind.Persistent, Buff: "player_aura_chaos_resist"),
        ["DisciplinePlayer"] = new(Kind.Persistent, Buff: "player_aura_energy_shield"),
        ["TransiencePlayer"] = new(Kind.Persistent, Buff: "player_aura_temporal"),
        ["MalicePlayer"] = new(Kind.Persistent),
        ["HeartOfIcePlayer"] = new(Kind.Persistent),
        ["FulminationPlayer"] = new(Kind.Persistent),
        ["ManaRemnantsPlayer"] = new(Kind.Persistent, Buff: "mana_remnants_visual"),
        ["LeylinesPlayer"] = new(Kind.Persistent, Buff: "leylines_reservation"),
        ["ScapegoatPlayer"] = new(Kind.Persistent, Buff: "perfect_crime_reservation"),
        ["AscendancyLeylinesPlayer"] = new(Kind.Persistent, Buff: "leylines_reservation"),
        ["MetaRemnantsOfKalguurPlayer"] = new(Kind.Persistent, Buff: "ward_remnants_visual"),
        ["AscendancyMetaRemnantsOfKalguurPlayer"] = new(Kind.Persistent, Buff: "ward_remnants_visual"),
        ["GrimFeastPlayer"] = new(Kind.Persistent, Buff: "grim_feast"),
        ["SiphonElementsPlayer"] = new(Kind.Persistent, Buff: "infusion_remnants_visual"),
        ["LeechBearerPlayer"] = new(Kind.Persistent, Buff: "leech_bearer_reservation"),
        ["MagmaBarrierPlayer"] = new(Kind.Persistent, Buff: "igneous_shield_buff"),
        ["ArcaneParryPlayer"] = new(Kind.Persistent, Buff: "arcane_parry_reservation"),
        ["SeethingMetalReservationPlayer"] = new(Kind.Persistent, Buff: "sword_assault_reservation"),
        ["BriarpatchPlayer"] = new(Kind.Persistent, Buff: "briarpatch_reservation"),
        ["JaggedEdgePlayer"] = new(Kind.Persistent, Buff: "jagged_edge_reservation"),
        ["SacrificePlayer"] = new(Kind.Persistent, Buff: "harvester_reservation"),
        ["ScrapCollectorPlayer"] = new(Kind.Persistent, Buff: "parts_scavenger_reservation"),
        ["HollowFocusPlayer"] = new(Kind.Persistent, Buff: "spectral_bells_buff"),
        ["LingeringIllusionPlayer"] = new(Kind.Persistent, Buff: "lingering_illusion_reserve"),
        ["VoidIllusionPlayer"] = new(Kind.Persistent, Buff: "void_illusion_reserve"),
        ["LifeRemnantsPlayer"] = new(Kind.Persistent, Buff: "life_remnants_visual"),
        ["SorceryWardPlayer"] = new(Kind.Persistent),
        ["FuturePastPlayer"] = new(Kind.Persistent, Buff: "foresight_reserve"),
        // Its stats are breach_walk_*; the buff of that name is taken for its own (inferred).
        ["IntoTheBreachPlayer"] = new(Kind.Persistent, Buff: "breach_walk_buff"),
        ["TemporalRiftPlayer"] = new(Kind.Persistent),
        ["VirtuousBarrierPlayer"] = new(Kind.Persistent, Buff: "gemling_barrier_reservation"),
        ["PyromanticPactPlayer"] = new(Kind.Persistent, Buff: "pyromantic_pact_reservation"),
        ["MetaCastFireSpellOnHitPlayer"] = new(Kind.Persistent, Buff: "cast_fire_spell_on_hit_reserve"),
        ["MetaSpellslingerPlayer"] = new(Kind.Persistent, Buff: "spellslinger_invocation_reserve"),
        ["ShardScavengerPlayer"] = new(Kind.Persistent, Buff: "shard_despoiler_reservation"),
        ["BerserkPlayer"] = new(Kind.Persistent, Buff: "berserk_reservation"),
        ["EternalRagePlayer"] = new(Kind.Persistent, Buff: "ceaseless_rage_reservation"),
        ["BlasphemyPlayer"] = new(Kind.Persistent, Buff: "blasphemy_reservation"),
        ["CulturalBannerEzomytePlayer"] = new(Kind.Persistent, Buff: "cultural_banner_ezomyte_reservation"),
        ["CulturalBannerMarakethPlayer"] = new(Kind.Persistent, Buff: "cultural_banner_maraketh_reservation"),
        ["CulturalBannerKaruiPlayer"] = new(Kind.Persistent, Buff: "cultural_banner_karui_reservation"),
        ["CulturalBannerVaalPlayer"] = new(Kind.Persistent, Buff: "cultural_banner_vaal_reservation"),
        ["CulturalBannerKalguurPlayer"] = new(Kind.Persistent, Buff: "cultural_banner_kalguur_reservation"),
        ["MetaMirageArcherPlayer"] = new(Kind.Persistent, Buff: "lingering_mirage_reservation"),
        ["WindDancerPlayer"] = new(Kind.Persistent, Buff: "wind_dancer_reservation"),
        ["WarBannerReservationPlayer"] = new(Kind.Persistent, Buff: "war_banner_reservation"),
        ["AttritionPlayer"] = new(Kind.Persistent, Buff: "attrition_reservation"),
        ["ScavengedPlatingPlayer"] = new(Kind.Persistent, Buff: "scavenged_plating"),
        ["AlchemistsBoonPlayer"] = new(Kind.Persistent, Buff: "alchemist_boon_reservation"),
        ["GrimBargainPlayer"] = new(Kind.Persistent, Buff: "grim_bargain_reservation"),
        ["CloakOfDarknessPlayer"] = new(Kind.Persistent, Buff: "cloak_of_darkness_reservation"),
        ["ArcticArmourPlayer"] = new(Kind.Persistent, Buff: "new_new_arctic_armour", Elements: Element.Cold),
        ["BloodBoilPlayer"] = new(Kind.Persistent, Buff: "blood_boil_reservation"),
        ["WitheringPresencePlayer"] = new(Kind.Persistent, Buff: "withering_presence_reservation"),
        ["OverwhelmingPresencePlayer"] = new(Kind.Persistent, Buff: "overwhelming_pressure_aura"),
        ["CombatFrenzyPlayer"] = new(Kind.Persistent, Buff: "combat_frenzy_reservation"),
        ["TimeOfNeedPlayer"] = new(Kind.Persistent, Buff: "time_of_need_reservation"),
        ["BarkskinPlayer"] = new(Kind.Persistent, Buff: "barkskin_reservation"),
        ["ChargeRegulationPlayer"] = new(Kind.Persistent, Buff: "charge_mastery_reservation"),
        ["TrinityPlayer"] = new(Kind.Persistent, Buff: "trinity_reserve_buff"),
        ["ElementalConfluxPlayer"] = new(Kind.Persistent, Buff: "elemental_conflux_reservation"),
        ["DefianceBannerReservationPlayer"] = new(Kind.Persistent, Buff: "defiance_banner_reservation"),
        ["DreadBannerReservationPlayer"] = new(Kind.Persistent, Buff: "dread_banner_reservation"),
        ["IronWardPlayer"] = new(Kind.Persistent, Buff: "warding_steel_reservation"),
        ["PlagueBearerPlayer"] = new(Kind.Persistent, Buff: "plague_bearer_reservation"),
        ["SavageFuryPlayer"] = new(Kind.Persistent, Buff: "wild_beast_reservation"),
        ["ConvalescencePlayer"] = new(Kind.Persistent, Buff: "convalescence_reservation"),
        ["MetaCastOnCritPlayer"] = new(Kind.Persistent, Buff: "cast_on_crit_reserve"),
        ["MetaCastOnElementalAilmentPlayer"] = new(Kind.Persistent, Buff: "cast_on_ailments_reserve"),
        ["MetaCastOnMinionDeathPlayer"] = new(Kind.Persistent, Buff: "cast_on_minion_death_reserve"),
        ["MetaCastOnBlockPlayer"] = new(Kind.Persistent, Buff: "cast_on_block_reserve"),
        ["MetaCastOnCharmUsePlayer"] = new(Kind.Persistent, Buff: "cast_on_using_charm_reserve"),       // Bijouborne
        ["MetaCastOnDodgePlayer"] = new(Kind.Persistent, Buff: "cast_on_dodge_roll_reserve"),
        ["MetaElementalInvocationPlayer"] = new(Kind.Persistent, Buff: "elemental_invocation_reserve"),
        ["AlignFatePlayer"] = new(Kind.Persistent, Buff: "spell_flux_reservation"),
        ["MetaFeralInvocationPlayer"] = new(Kind.Persistent, Buff: "feral_invocation_reserve"),
        ["MetaBarrierInvocationPlayer"] = new(Kind.Persistent, Buff: "barrier_invocation_reserve"),
        ["MetaReapersInvocationPlayer"] = new(Kind.Persistent, Buff: "melee_kill_invocation_reserve"),
        ["InfernalCryPlayer"] = new(Kind.Warcry, Buff: "infernal_cry", Elements: Element.Fire),
        ["SeismicCryPlayer"] = new(Kind.Warcry),
        ["FortifyingCryPlayer"] = new(Kind.Warcry),
        ["AncestralCryPlayer"] = new(Kind.Warcry),
        ["IntimidatePlayer"] = new(Kind.Warcry),
        ["WhispersOfTheDamnedPlayer"] = new(Kind.Warcry, Elements: Element.Chaos, EmpowersAnyAttack: true),
        ["FerociousRoarMetaPlayer"] = new(Kind.Warcry, EmpowersAnyAttack: true),
        ["WolfLunarBlessingPlayer"] = new(Kind.Warcry),
        ["WolfArcticHowlPlayer"] = new(Kind.Warcry, Elements: Element.Cold, EmpowersAnyAttack: true),
        ["EmergencyReloadPlayer"] = new(Kind.ReloadAll, Buff: "emergency_reload_visual"),
        ["BarragePlayer"] = new(Kind.EmpowerRepeats, Buff: "empower_barrage_visual"),
        ["DetonatePlayer"] = new(Kind.DetonateTraps),
        ["ContingencyPlanPlayer"] = new(Kind.ContingencyPlan, Buff: "contingency_plan"),
    };

    /// <summary>The server's handling of a granted effect, or null for the skills it does not handle here.</summary>
    public static Info? Of(string effectId) => effectId == Poe2Squire.Effect && !Poe2Squire.Enabled ? null : ById.GetValueOrDefault(effectId);

    // The skills that only unique items grant and that do what a gem's does, with their own numbers: by their texts (ActiveSkills) and stats.
    static readonly Dictionary<string, string> SameAs = new(StringComparer.Ordinal)
    {
        ["UniqueHeraldOfAshPlayer"] = "HeraldOfAshPlayer", ["UniqueHeraldOfIcePlayer"] = "HeraldOfIcePlayer", ["UniqueHeraldOfThunderPlayer"] = "HeraldOfThunderPlayer",
        ["UniqueAtziriHeraldPlayer"] = "HeraldOfBloodPlayer", ["UniqueWitheringPresencePlayer"] = "WitheringPresencePlayer",
    };

    /// <summary>The skill whose rules a skill plays: an item's version of a gem's is that gem's; any other its own.</summary>
    public static string? RuleOf(string? effectId) => effectId is null ? null : SameAs.GetValueOrDefault(effectId, effectId);

    /// <summary>The varieties of every minion skill here, for the generator's list (monster_varieties.py MINIONS).</summary>
    public static IEnumerable<string> Varieties => ById.Values.Select(i => i.Variety).OfType<string>().Distinct();

    /// <summary>The elements a gem's tags name (GemTags 0 fire, 1 cold, 2 lightning, 3 chaos, 30 physical); physical when
    /// none.</summary>
    public static Element ElementsOfTags(IEnumerable<int> tags)
    {
        var e = Element.None;
        foreach (int t in tags)
            e |= t switch { 0 => Element.Fire, 1 => Element.Cold, 2 => Element.Lightning, 3 => Element.Chaos, 30 => Element.Physical, _ => Element.None };
        return e == Element.None ? Element.Physical : e;
    }

    /// <summary>GemTags rows the server reads. 1.0 (build 27491293) added rows before minion and attack: 8 is melee and 13
    /// aura there, and all 304 gems with the skill type Attack have 14, all 63 with Minion 9, also in 1.0.1. The other
    /// numbers are build 26744644's.</summary>
    public const int FireTag = 0, SpellTag = 4, SlamTag = 35;
    public static int MinionTag => 9;
    public static int AttackTag => 14;

    // GemTags Ids of the rows a "+N to Level of all ... Skills" stat can name (1.0, build 27491293).
    static readonly Dictionary<string, int> LevelTags100 = new(StringComparer.Ordinal)
    {
        ["fire"] = 0, ["cold"] = 1, ["lightning"] = 2, ["chaos"] = 3, ["spell"] = 4, ["projectile"] = 5, ["melee"] = 8, ["minion"] = 9,
        ["strength"] = 10, ["dexterity"] = 11, ["intelligence"] = 12, ["attack"] = 14, ["curse"] = 18, ["totem"] = 20, ["trap"] = 21,
        ["warcry"] = 26, ["herald"] = 29, ["physical"] = 30, ["strike"] = 32, ["nova"] = 33, ["slam"] = 35, ["mark"] = 36, ["grenade"] = 53,
        ["hazard"] = 59, ["plant"] = 64, ["wind"] = 65, ["storm"] = 66,
    };
    const string LevelStat = "_skill_gem_level_+";

    /// <summary>The levels these stats add to a skill gem with these GemTags rows: attack_skill_gem_level_+,
    /// projectile_skill_gem_level_+, cold_spell_skill_gem_level_+ (every tag named must be the gem's), all_skill_gem_level_+ and
    /// elemental_skill_gem_level_+. A stat naming anything else (corrupted, sword) adds nothing here.</summary>
    public static int GemLevelsAdded(IEnumerable<KeyValuePair<string, int>> stats, IReadOnlyCollection<int> tags)
    {
        int added = 0;
        foreach (var (id, value) in stats)
            if (id.EndsWith(LevelStat, StringComparison.Ordinal)
                && id[..^LevelStat.Length].Split('_').All(word => word == "all" || (word == "elemental" ? tags.Any(t => t is 0 or 1 or 2)
                    : LevelTags100.TryGetValue(word, out int tag) && tags.Contains(tag)))) added += value;
        return added;
    }

    /// <summary>Whether a player's minion of this variety carries its variety's skills (<see cref="Poe2MonsterSkills.Equip"/>): those of <see cref="NeedsSkills"/>,
    /// the companions, the raven flock, the artillery and monsters which can be tamed or bound.</summary>
    public static bool CarriesItsSkills(string varietyId, Poe2Monsters.Variety? variety) => CarriesAnyway(varietyId, variety)
        || (variety is { Spectre: not 0 } && !DedicatedMinions.Contains(varietyId));

    static bool CarriesAnyway(string varietyId, Poe2Monsters.Variety? variety) => NeedsSkills(varietyId) || variety is { Beast: not 0 } || CompanionVarieties.Contains(varietyId);

    /// <summary>Whether it carries them for Bind Spectre alone.</summary>
    internal static bool OnlyAsSpectre(string varietyId, Poe2Monsters.Variety? variety) => !CarriesAnyway(varietyId, variety) && CarriesItsSkills(varietyId, variety);

    // Some player-only rows (the hound, offerings, etc.) also have a Spectre hash. Their gems already
    // define what skills they use. Do not change their Actor layout when enabling wild monster skills.
    static readonly HashSet<string> DedicatedMinions = [.. Varieties, Poe2Monsters.UnearthMinion, Poe2Squire.Variety];

    static readonly HashSet<string> CompanionVarieties = [.. new[] { "SummonAzmerianWolfPlayer", "WolfPackPlayer", "HyenaCacklePlayer", "WerewolfPackPlayer", WildProtector,
        "SummonMistRavenPlayer", "RhoaMountPlayer", "SummonSpiralingConspiracyPlayer", SupportingFire, ManifestWeapon }.Select(id => ById[id].Variety).OfType<string>()];

    /// <summary>A Skeleton minion (the offerings impale one).</summary>
    public static bool IsSkeleton(string varietyId) => varietyId.StartsWith(Skeletons, StringComparison.Ordinal);

    /// <summary>A minion that needs more of its variety's skills than its attack: the skeletons (their Commands, the Cleric's two), Bone
    /// Offering's spike, whose skill is the shields' explosion, and a Husk (its cloud).</summary>
    public static bool NeedsSkills(string varietyId) => IsSkeleton(varietyId) || varietyId is "Metadata/Monsters/OfferingSpike/BoneOfferingSpike" or "Metadata/Monsters/Zombies/PlayerSummoned/PlayerSummonedHusk"
        // The djinns of the Disciple of Varashta, who do nothing but what they are commanded, and her beetles.
        || varietyId.EndsWith("Djinn", StringComparison.Ordinal) || varietyId.EndsWith("/CorpseBeetlePlayerSummoned", StringComparison.Ordinal);

    /// <summary>A Skeletal Cleric heals minions instead of attacking (its first effect is add_buff_to_target).</summary>
    public static bool IsHealer(string varietyId) => varietyId == Skeletons + "SkeletonClericPlayerSummoned_";

    /// <summary>A monster's Power for warcries and Glory (KeywordPopups Power: normal 1, magic 2, rare 5, a unique always 20).</summary>
    public static int Power(Protocol.Instance.MonsterRarity rarity) => (int)Poe2FlaskRules.MonsterPower(rarity);
}
