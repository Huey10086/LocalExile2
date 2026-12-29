"""Writes data/poe2/gems.json: PoE2's skill gems and uncut gems (PORTING-POE2.md, wave 30).

    python scripts/re/poe2/gems.py

"skills": one entry per SkillGems row whose base item is under Metadata/Items/Gems/ or Metadata/Items/Gem/ and has a
granted effect: the base item (id, BaseItemTypes row, name, HASH32), the gem's colour (GemColour: 1 red, 2 green,
3 blue, 4 white), its kind ("skill", "support" or "spirit": gem_kind()), MinLevelReq, "tier" (CraftingLevel, the lowest
level of an uncut gem it is cut from; 0: never), "experience" (its ItemExperienceType's list, when that is not type 0), the
attribute requirement percents, "requiredLevels" (the character level it needs at each gem level: required_levels()),
"inherentGold" (what the skill adds to the base gold of an item that carries it, by skill level: inherent_gold()), the SkillGems and GemEffects rows (what the gem window may send), the GemEffects tags, the granted effect (GrantedEffects row and Id, its ActiveSkills Id
and name, the effect HASH32) and, per gem level, the GrantedEffectsPerLevel row and the GrantedEffectStatSetsPerLevel
rows the Actor's skill record refers to (the effect's StatSet first, then its AdditionalStatSets). Only the first of a
gem's GemEffects is taken (the regular gem; the others are variants). "effect" has
"minion": the effect has a MinionType (the server must know it to write its skill); such a gem's levels also have
"minionLevel", "minionLimit" and "durationMs" (minion()), as have those of an effect whose stat set names a
display_minion_monster_type (Raise Zombie, Raging Spirits). Every skill level may have "spirit" (the Spirit a
persistent skill takes), "baseDamage" (a spell's resolved base damage) and "stats" (K3_STATS: k3_values()).
An attack gem (K2) also has "skillTypes" (ActiveSkillTypes Ids) and "weapons" (the WieldableClasses rows its weapon
requirement takes), and each level's combat values the attack speed multiplier ("speed"), the hits' projectiles, pierce,
chains, stun multiplier and flags (combat()) and, for a crossbow ammo gem, its "shot" (the effect that fires the loaded
bolts). `python scripts/re/poe2/gems.py <file>` writes elsewhere (to compare).
"uncut": the uncut gems (UncutGems tiers and the other Metadata/Items/Gems/*Uncut* bases): id, row, name, HASH32, tier
(the gem level the cut gem gets) and kind.
"starting": each Characters row's StartSkillGem (the gem a new character of that class starts with: Rolling Slam for
the Warrior, Spark for the Sorceress ...): the character Id (the class's object type) and the gem's BaseItemTypes row.

"triggered": the effects TRIGGERED names, which no gem has of its own but another skill sets off, in the form of a skill
entry (id: the effect's; row, hash and the gem's columns 0).

The server grants a socketed gem's skill from this (Poe2Gems); the items themselves need data/poe2/item-types.json to
hold the gems too (item_types.py). Files come from the Steam bundles through steamdump, cached in Tools/re/out/poe2.
"""
import collections
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import dat  # noqa: E402

OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(REPO, "data", "poe2", "gems.json")
PREFIXES = ("Metadata/Items/Gems/", "Metadata/Items/Gem/")
# Skills that other skills set off (GrantedEffects Ids): the Living Lightning supports' minion and its bolt, and Wind
# Dancer's Gale Force; the banner War Banner's gem places (its second effect); the shockwave of the attacks Intimidate
# empowers; what the thrown traps set off; what Iron Ward, Plague Bearer, Convalescence and Magma Barrier release; and the
# other two banners' placed skills; the skill Blink puts in the dodge roll's place; the blasts of Armour Explosion, Impending
# Doom, Imminent Doom, Fiery Death and Elemental Discharge; Wasting Hex's and Reprieve's debuffs.
TRIGGERED = ("TriggeredLivingLightningAttackPlayer", "TriggeredLivingLightningAttackPlayerTwo", "LivingLightningZapAttack",
             "LivingLightningZapAttackTwo", "TriggeredWindDancerPlayer", "WarBannerPlayer",
             # Theirs when the supported skill is a spell.
             "TriggeredLivingLightningSpellPlayer", "TriggeredLivingLightningSpellPlayerTwo", "LivingLightningZapSpell", "LivingLightningZapSpellTwo",
             "TriggeredIntimidateShockwavePlayer", "ShrapnelTrapPlayer", "FireTrapPlayer", "ConcussiveTrapPlayer",
             "FreezingTrapPlayer", "PoisonTrapPlayer", "ElectrocutionTrapPlayer", "NullTrapPlayer", "ClusterTrapPlayer",
             # Grasp of Darkness: of Null Trap, Blade of Night. Virulent Burst: of Viper Strike.
             "EngulfedInDarknessPlayer", "TriggeredViperStrikeNovaPlayer", "IronWardNovaPlayer", "PlagueBearerNovaPlayer", "ConvalescenceActivePlayer",
             "MagmaSprayPlayer", "DefianceBannerPlayer", "DreadBannerPlayer", "BlinkPlayer",
             "SpiritsOfSoleraiSpell", "BlessingOfLunarisBeamSpellPlayer", "StormshroudPlayer", "TriggeredTrailOfCaltropsPlayer",
             "TriggeredArmourExplosionPlayer", "DoomBlastPlayer", "DoomBlastPlayerTwo",
             "TriggeredFieryDeathPlayer", "TriggeredElementalDischargePlayer", "TriggeredWastingHexPlayer", "TriggeredReprievePlayer",
             # A Ravenous Swarm's attack: its armour break by the gem's level.
             "RavenousSwarmAttack",
             # What the placed banners of the Standards leave: whirlwinds, stones, blood, runes.
             "CulturalBannerMarakethWhirlwindPlayer", "CulturalBannerKaruiStonePlayer", "CulturalBannerVaalBloodPoolPlayer", "CulturalBannerKalguurRunePlayer",
             # Buried Blade: of Earthrend and Blade Plunge, of Rain of Steel, of the support Blade Eruption; Seething Metal's sword.
             "TriggeredBladePillarPlayer", "TriggeredBladePillarPlayerHighLimit", "TriggeredBladePillarOnHitPlayer",
             "SeethingMetalProjectilePlayer",
             # What a Dark Effigy and a Burning Effigy fire.
             "DarkEffigyProjectilePlayer", "FlameEffigyProjectilePlayer",
             # The Master at Arms' warbands, and the Assassin's Bloodstalker.
             "RedbladeForgeFlarePlayer", "RedbladeForgeEruptionPlayer", "MutewindTempestSnowballPlayer",
             "BrinerotLivingLightningPlayer", "BrinerotLivingLightningZapPlayer", "BrinerotArcingLightningPlayer",
             "BloodstalkerProjectilePlayer",
             # Fragments of the Past, and Izaro's Prototype.
             "FragmentsOfThePastFragmentPlayer", "AscendancyFragmentsOfThePastFragmentPlayer", "IzarosPrototypePulsePlayer",
             # The Command skills the djinns' own gems give (their second effects).
             "CommandWaterDjinnBubblePlayer", "CommandSandDjinnKnifeThrowPlayer", "CommandFireDjinnLivingBombPlayer",
             "CommandCorpseBeetleExplodePlayer",
             # Ready Stance: the second effect of Bloodied Blade, Sand Scour and Gladiator's Prowess.
             "ReadiedStancePlayer",
             # What a crossbow's loaded bolts do (a "shot" has its main hit only), and what attacks of the bow, spear,
             # crossbow and quarterstaff set off.
             "ArmourPiercingBoltsPlayer", "ExplosiveShotPlayer", "FragmentationRoundsPlayer", "GalvanicRoundsPlayer",
             "GlacialBoltPlayer", "HailstormRoundsPlayer", "HighVelocityRoundsPlayer", "IceShardsPlayer",
             "IncendiaryShotPlayer", "PermafrostBoltsPlayer", "PlasmaBlastPlayer", "RapidShotPlayer",
             "ShockburstShardsPlayer", "SiegeCascadePlayer", "StormblastBoltsPlayer", "EscapeShotIceFragmentPlayer",
             "IceTippedArrowsIceFragmentPlayer", "ArtilleryBallistaProjectilePlayer", "SiegeBallistaProjectilePlayer",
             "ChargedStaffShockwavePlayer", "ShatteringPalmExplosionPlayer", "StaggeringPalmProjectilePlayer",
             "ToxicDomainPustulePlayer", "BloodhoundsMarkExplosionPlayer",
             # What the buffs of unique armour set off: Serpent Bearer, Stone Ward, Arctic Tomb, Frostflame, Shadow Illusion, Black Powder Blitz.
             "SerpentBearerNovaPlayer", "StoneWardActivePlayer", "TriggeredArcticTombPlayer", "TriggeredFrostflamePlayer",
             "ExplodeShadowIllusionPlayer", "ShadowIllusionSpawnPlayer", "BlackPowderBlitzPlayer",
             # Grim Feast's Grim Resurrection; what Blood Reservoir expels.
             "GrimFeastResummonPlayer", "LeechBearerActivePlayer",
             # The copy Lingering Illusion leaves.
             "LingeringIllusionSpawnPlayer",
             # Pounce's mark and the wolf that rises from it; Savage Fury's frenzy.
             "WolfPounceMarkPlayer", "WolfPounceSummonWolfPlayer", "SavageFuryActivePlayer",
             # What supports set off: Corrupting Cry, Bone Shrapnel, Stomping Ground, Brambleslam, Skittering Stone.
             "TriggeredCorruptingCryPlayer", "TriggeredCorruptingCryTwoPlayer", "TriggeredBoneShrapnelPlayer",
             "StompingGroundShockwavePlayer", "TriggeredBrambleslamPlayer", "TriggeredSkitteringStonePlayer",
             "TriggeredSkitteringStonePlayerTwo",
             # What the supports of the third team make a skill trigger (InstanceSessionPoe2.SupportTriggers.cs and beside it).
             "PlagueBurstPlayer", "TriggeredManaFlarePlayer", "TriggeredManaFlareAttackPlayer",
             "TriggeredDecayingHexPlayer", "TriggeredArmourImplosionPlayer", "TriggeredBurningRunesPlayer",
             "TriggeredBattershoutExplosionPlayer", "TriggeredCaltropsPlayer", "TriggeredHaemocrystalsPlayer",
             "TriggeredQuillburstPlayer", "TriggeredVolcanicEruptionPlayer", "TriggeredStaticShocksPlayer",
             "TriggeredStaticShocksAttackPlayer", "TriggeredLightningBurstPlayer",
             "TriggeredSupportFrozenSpiteIceFragmentPlayer", "TriggeredShockingRiftPlayer",
             "TriggeredShockingRiftAttackPlayer", "TriggeredCreepingChillPlayer", "TriggeredExplosiveGrowthPlayer",
             "TriggeredExplosiveGrowthAttackPlayer", "TriggeredExplosiveGrowthPlayerTwo",
             "TriggeredExplosiveGrowthAttackPlayerTwo", "TriggeredFanTheFlamesPlayer", "TriggeredFanTheFlamesSpellPlayer",
             "TriggeredFanTheFlamesPlayerTwo", "TriggeredFanTheFlamesSpellPlayerTwo", "TriggeredDeadlyCurrentPlayer",
             "TriggeredDeadlyCurrentAttackPlayer", "TriggeredPoisonSporesPustulePlayer", "TriggeredDeadlyResolvePlayer",
             "TriggeredEmpoweredSparkPlayer", "TriggeredEmpoweredSparkPlayerTwo", "TriggeredLunarBombardmentPlayer",
             "TriggeredCatalysingDischargePlayer", "TriggeredCatalysingDischargeAttackPlayer",
             "TriggeredChargedMarkPlayer", "TriggeredImpalingBladePlayer", "TriggeredImpalingBladePlayerTwo",
             "TriggeredImpalingBladePlayerThree", "TriggeredSupportGougePlayer", "TriggeredSupportDismemberPlayer",
             "TriggeredInfernalEmpowermentExplosionPlayer", "TriggeredSupportSplinteringIceIceFragmentSpellPlayer",
             "TriggeredSupportSplinteringIceIceFragmentAttackPlayer", "TriggeredVolatileShadesExplosionPlayer",
             "TriggeredExplosiveRetreatPlayer", "CloudOfVipersAttackPlayer", "CloudOfVipersSpellPlayer",
             "TriggeredCraterPlayer", "ConcussiveRunesPlayer", "TriggeredRuneforgedBladesPlayer", "TriggeredFistOfKalguurPlayer",
             # The Wave of Justice of Honourbound Blade.
             "HonourboundBladeShockwavePlayer",
             # The Voltaic Beam of a projectile shot through Voltaic Barrier.
             "VoltaicBarrierTriggeredChainLightningPlayer",
             # What the lineage supports trigger (InstanceSessionPoe2.LineageTriggers.cs and beside it).
             "TriggeredLightningDetonateDeadPlayer", "TriggeredXibaquasRendingPlayer", "TriggeredBloodNovaPlayer",
             "TriggeredBoneSpirePlayer", "TriggeredSevirasWrathBeamPlayer", "SoleraisSpiteOrbPlayer",
             "TriggeredFracturedSelfPlayer", "TriggeredLundarasGalePlayer", "TriggeredMorrigansInsightPlayer",
             "SupportTriggeredAnnihilationPlayer", "ChaosFrogExplosionPlayer", "TriggeredCorruptingCryThreePlayer", "TriggeredSplinterExplosionHardyTotems",
             # Void Illusion's Shade and the explosion of one that an enemy destroys.
             "VoidIllusionSpawnPlayer", "ExplodeVoidIllusionPlayer",
             # What the player's Shades do: the dash of Shadow Assault, the backstab of Shadow Extraction, a demonic Shade's whip.
             "ShadowAssaultShadeStabPlayer", "ShadowExtractionBackstabPlayer", "NightmareStrikePlayer",
             # What an attack that Temper Weapon empowers sets off, and the three skills of Apocalypse.
             "TemperWeaponCombustionPlayer", "ApocalypseColdPlayer", "ApocalypseFirePlayer", "ApocalypseLightningPlayer",
             # What the buffs of Shock and Awe, Slicing Winds, Walking Calamity and Lunar Blessing set off (GemEffects' AdditionalGrantedEffects).
             "ChargedArcBoltsPlayer", "SlicingWindsShockwavePlayer", "WalkingCalamityMeteorPlayer", "WolfLunarBlessingBeamAttackPlayer",
             # The Molten Forge's anvil; what the totem, the cries and the embodiment of the Warrior set off.
             "MoltenForgeAnvilPlayer", "ShockwaveTotemQuakePlayer", "InfernalCryCorpseExplosionPlayer",
             "FortifyingCryShockwavePlayer", "AncestralCryShockwavePlayer", "AncestralCryProjectilePlayer",
             # The Shade Scapegoat (Perfect Crime) leaves of a hit on the player.
             "CreateShadeScapegoatPlayer",
             # The Command skills of the skeletons' gems (their second effects).
             "CommandSkeletalReaversPlayer", "CommandSkeletalBrutesPlayer", "CommandSkeletalFrostMagePlayer",
             "CommandSkeletalStormMagePlayer", "CommandSkeletalArsonistPlayer", "CommandSkeletalSniperPlayer",
             # Eternal Hunt, Mirror Breaker and Mad Flight: the Azmerian Wolf's, the Mist Raven's and the Spiralling Conspiracy's.
             "CommandPackleaderPlayer", "CommandMistRavenPlayer", "CommandMadFlightPlayer",
             # Death From Above, of the Tactician's Supporting Fire.
             "CommandDeathFromAbovePlayer",
             # Arcane Wave, of Arcane Parry.
             "ArcaneParryExplosionPlayer",
             # What the Squire does on Rapid Reposition, Bolstered Bulwark and Fervent Cry.
             "LeapSlamSquire", "ShieldWallSquire", "WarcrySquire")
GEM_PATHS = tuple(p.casefold() for p in PREFIXES)


def combat(stat_sets, stat_ids, multipliers, set_rows, level_rows, level_stats=None):
    """A gem level's combat values: the main stat set's added attack time (total_attack_time_+_ms; see added_attack_ms) and action distance
    (attack_maximum_action_distance_+), and its hits as [BaseMultiplier (1/10000, more or less damage), area radius
    (game units, 0 without one), projectiles, targets pierced, chains, stun multiplier (%), flags]: the main set's, or
    the additional sets' when the main one deals no damage (Rolling Slam's first and second slam). The last five are
    the attack values (K2, attack skills): base_number_of_projectiles (1 for a projectile set without it),
    projectile_base_number_of_targets_to_pierce (255 with always_pierce), number_of_chains,
    active_skill_hit_damage_stun_multiplier_+%_final, flags 1 projectile (base_is_projectile and not
    projectiles_are_not_fired), 2 area damage (is_area_damage), 4 hidden from the gem's usage stats (a part that needs a
    condition: Boneshatter's shockwave, Lightning Arrow's arcs). A set's level stats (GESSPL AdditionalStats) override
    its constants."""
    level_stats = level_stats or {}

    def constants(s, r=None):
        st = stat_sets[s]
        out = {stat_ids[k]: v for k, v in zip(st["ConstantStats"] or [], st["ConstantStatsValues"] or [])}
        out.update(level_stats.get(r, {}))
        return out

    def implicit(s):
        return {stat_ids[k] for k in stat_sets[s]["ImplicitStats"] or []}

    main = constants(set_rows[0], level_rows[0])
    damaging = [(s, r) for s, r in zip(set_rows, level_rows) if r is not None]
    if "base_deal_no_damage" in implicit(set_rows[0]) and len(damaging) > 1:
        damaging = damaging[1:]
    else:
        damaging = damaging[:1]
    hits = []
    for s, r in damaging:
        c, flags = constants(s, r), implicit(s)
        radius = c.get("active_skill_base_area_of_effect_radius") or c.get("active_skill_base_secondary_area_of_effect_radius") or 0
        projectile = "base_is_projectile" in flags and "projectiles_are_not_fired" not in flags
        hits.append([multipliers.get(r, 0), radius,
                     c.get("base_number_of_projectiles", 1 if projectile else 0),
                     255 if "always_pierce" in flags else c.get("projectile_base_number_of_targets_to_pierce", 0),
                     c.get("number_of_chains", 0), c.get("active_skill_hit_damage_stun_multiplier_+%_final", 0),
                     (1 if projectile else 0) | (2 if "is_area_damage" in flags and c.get("is_area_damage", 1) != -1 else 0)
                     | (4 if "display_statset_hide_usage_stats" in flags else 0)])
    return {"attackMs": main.get("total_attack_time_+_ms", 0), "reach": main.get("attack_maximum_action_distance_+", 0), "hits": hits}


def added_attack_ms(values, gepl):
    """The gem level's added attack time: 0.5.5 has it as the stat total_attack_time_+_ms, which combat() read; no stat
    set of 1.0 names that stat, and GrantedEffectsPerLevel's last column (schema _23, not in 0.5.5) holds it (Leap Slam
    650, Rolling Slam 1000, Plasma Blast 2000 in both)."""
    return values["attackMs"] or gepl.get("_23") or 0


def gem_kind(gem, effect):
    """What the gem is cut from, as 1.0's gem window sorts it (build 27491293, 0x140b8f3f0-0x140b8f44b): a support
    (GemType 1), a spirit gem (SkillGems byte +0xf8, schema _33, whatever the GemType: Herald of Ash has 0) or a skill gem
    (Pounce and Spell Totem have GemType 2). 0.5.5's tables have no such byte: GemType 2 is a spirit gem there."""
    if effect["IsSupport"]:
        return "support"
    return "spirit" if gem.get("_33", gem["GemType"] == 2) else "skill"


def experience_lists(rows):
    """{ItemExperienceTypes row: the Experience of its levels 1, 2, ...} (ItemExperiencePerLevel). A gem's SkillGem component
    holds experience, from which the client takes the level (Poe2Gems.Gem.ItemExperience). 1.0's types 32 to 46 have one
    level only (44, Cast on Death's: level 14 at 0): the levels below a type's first take its experience."""
    levels = {}
    for r in rows:
        levels.setdefault(r["ItemExperienceType"], {})[r["ItemCurrentLevel"]] = r["Experience"]
    return {t: [by.get(n, by[min(by)]) for n in range(1, max(by) + 1)] for t, by in levels.items()}


def attack_skill(effect, skill, gepl, skill_types, requirements):
    """An attack's extra values (K2): per level the GEPL AttackSpeedMultiplier ("speed", percent: -40 is an attack speed
    of 60 % of the weapon's); per gem the WieldableClasses rows its ActiveSkillWeaponRequirement takes ("weapons", the
    hand's row must be one: Rolling Slam [5, 10] any mace) and the ActiveSkillTypes ids ("skillTypes": Attack, Melee,
    Slam, Projectile ...), from which the server picks the attack's shape."""
    level = {"speed": gepl["AttackSpeedMultiplier"]} if gepl["AttackSpeedMultiplier"] else {}
    # 1.0.1 has no stat set with total_attack_time_+_ms: the added attack time is a GEPL column the schema does not name
    # yet, its last one (Rolling Slam 1000, Sunder 700, Leap Slam 650, Boneshatter 450).
    if gepl.get("_23"):
        level["attackMs"] = gepl["_23"]
    gem = {}
    if skill is not None:
        gem["skillTypes"] = [skill_types[t] for t in skill["ActiveSkillTypes"] or []]
        if skill["WeaponRequirements"] is not None:
            gem["weapons"] = requirements[skill["WeaponRequirements"]]["WieldableClasses"] or []
    return level, gem


def minion(values, level, minion_type, minion_levels, stat_ids, stat_set, per_level):
    """A minion skill's values at a gem level (wave 51): the minions' level (MinionGemLevelScaling: Unearth's Bone
    Crawlers are level 2 at gem level 1), how many may be out at once (the MinionType's LimitStat,
    number_of_skeletal_constructs_allowed, given by the level's base_ stat: 8 at gem level 1) and their duration
    (base_skill_effect_duration in ms: 15000)."""
    stats = {**{stat_ids[k]: v for k, v in zip(stat_set["ConstantStats"] or [], stat_set["ConstantStatsValues"] or [])},
             **per_level}
    if level in minion_levels:
        values["minionLevel"] = minion_levels[level]
    limit = minion_type is not None and minion_type["LimitStat"] is not None and stat_ids[minion_type["LimitStat"]]
    if limit and (stats.get("base_" + limit) or stats.get(limit)):
        values["minionLimit"] = stats.get("base_" + limit) or stats[limit]
    elif (allowed := [v for k, v in stats.items() if k.startswith("base_number_of_") and k.endswith("_allowed") and v]):
        # Raise Zombie and Raging Spirits have no MinionType: their limit is the skill's own base_number_of_*_allowed
        # (zombies 10, raging spirits 10).
        values["minionLimit"] = allowed[0]
    if stats.get("base_skill_effect_duration"):
        values["durationMs"] = stats["base_skill_effect_duration"]


# A support's "more damage" stats the server applies to every hit of the skill it supports: support_..._damage_+%_final
# stats without a condition in their name (Martial Tempo's melee physical 35, Brutality's 25, Multishot's less).
CONDITIONAL = ("while", "per_", "from", "_vs_", "minion", "enraged", "over_time", "stun", "lingering", "repeat", "low_life",
               "randomise", "poise", "combo", "command", "fortress", "detonation", "ignite", "forked_projectile")


COST_KEYS = {"Mana": "mana", "ManaPerMinute": "manaPerMinute"}


def costs(cost_types, wanted, amounts):
    """A level's mana costs: "mana" for each use, "manaPerMinute" for a channel's time (Cyclone 438 at level 1, 7.3 a
    second). <cost_types>: the CostTypes Ids by row. main() writes the other resources, and every one of a channel
    ("perMinute")."""
    return {COST_KEYS[cost_types[t]]: amount for t, amount in zip(wanted or [], amounts or [])
            if t is not None and cost_types[t] in COST_KEYS}


def support(stat_sets, stat_ids, stat_set, gepl):
    """A support gem level's values the server applies (InstanceGemsPoe2.Supported): GrantedEffectsPerLevel
    CostMultiplier (percent; Magnified Area 130), the combined "more damage" percent of its unconditional
    support_*damage_+%_final stats, its base_skill_area_of_effect_+% and its *cost_+%_final (Efficiency -30)."""
    st = stat_sets[stat_set]
    more, area, cost = 1.0, 0, 0
    for k, v in zip(st["ConstantStats"] or [], st["ConstantStatsValues"] or []):
        name = stat_ids[k]
        if name.startswith("support_") and name.endswith("damage_+%_final") and not any(c in name for c in CONDITIONAL):
            more *= 1 + v / 100
        elif name == "base_skill_area_of_effect_+%":
            area += v
        elif name.startswith("support_") and name.endswith("cost_+%_final"):
            cost += v
    return {"costMultiplier": gepl["CostMultiplier"] or 100, "more": round((more - 1) * 100), "area": area, "cost": cost}



# The stats of a skill's main stat set the server reads for minions, curses, marks, offerings, persistent buffs and
# warcries (InstanceSessionPoe2.Curses.cs / .Buffs.cs / .MinionSkills.cs): written per level as "stats" (constants and
# the level's own, ints only).
K3_STATS = re.compile(
    r"^(base_skill_effect_duration|base_secondary_skill_effect_duration|active_skill_base_area_of_effect_radius"
    r"|curse_delay_duration_ms|minion_base_resummon_time_ms|skill_desired_initial_amount|skill_desired_amount_override"
    r"|first_X_minions_have_0_base_spirit_reservation|explosion_delay_ms|corpse_explosion_monster_life_permillage_[\w+%\-]+"
    r"|number_of_marks_allowed_per_type|skill_raging_spirits_max_per_action|herald_of_ash_[\w+%\-]+"
    r"|base_skill_debuff_[\w+%\-]+|base_skill_buff_[\w+%\-]+|enemy_additional_critical_strike_multiplier_against_self"
    r"|bone_offering_[\w+%\-]+|pain_offering_[\w+%\-]+|power_offering_[\w+%\-]+|infernal_cry_[\w+%\-]+|seismic_cry_[\w+%\-]+|warcry_[\w+%\-]+"
    r"|archmage_[\w+%\-]+|base_number_of_[\w+%\-]+_allowed|display_minion_monster_type|skill_curses_cannot_apply_to_targets_above_level"
    r"|zombie_[\w+%\-]+|infernal_familiar_[\w+%\-]+)$")

def k3_values(values, e, stat_sets, stat_ids, level_row_stats, gepl, level_row):
    """A spell's "baseDamage" and the K3_STATS of the main stat set at this level (the Spirit a persistent skill takes is
    K0's "spirit")."""
    # A spell's base damage at this level: the two BaseResolvedValues of its spell_minimum / maximum_base_* (or a warcry's
    # secondary_*) float stats (Detonate Dead 19-28 fire at level 1, Seismic Cry 7-10 physical).
    floats = [stat_ids[k] for k in level_row.get("FloatStats") or []]
    resolved = level_row.get("BaseResolvedValues") or []
    if len(resolved) >= 2 and len(floats) >= 2 and "minimum_base" in floats[0] and "maximum_base" in floats[1]:
        values["baseDamage"] = [resolved[0], resolved[1]]
    stats = {}
    # The additional stat sets' constants first (Herald of Ash's burning: its on-kill set), the main set's over them.
    for s in [*(e["AdditionalStatSets"] or []), e["StatSet"]]:
        st = stat_sets[s]
        stats.update({stat_ids[k]: v for k, v in zip(st["ConstantStats"] or [], st["ConstantStatsValues"] or [])})
    stats.update(level_row_stats)
    kept = {k: v for k, v in stats.items() if isinstance(v, int) and K3_STATS.match(k)}
    if kept:
        values["stats"] = kept
    return stats


DAMAGE = ("physical", "fire", "cold", "lightning", "chaos")


def level_sets(stat_sets, stat_ids, gesspl, set_ids, set_rows):
    """The skills' per-level stat sets (K0, the skill engine): for each stat set the level has (the effect's StatSet,
    then its AdditionalStatSets, as the record's rows), its level stats (AdditionalStats), its resolved base damage
    {element: [min, max]} (BaseResolvedValues for the FloatStats spell_/attack_/secondary_ minimum/maximum_base_*_damage;
    the client's tooltip numbers), its damage over time per minute {element: value} and its BaseMultiplier; "weapon" and "critical" are the damage and the
    crit chance (1/100 %) of an attack that brings its own weapon values (main_ / off_hand_weapon_*_damage: a shield skill's
    3-5, a concoction's), used instead of the item's; "spellCritical" is a spell's own (1/100 %). A resolved value that is none of these stays a stat (Scavenged Plating's thorns); "set" is
    the set's index in the effect's "sets" (a level can lack one)."""
    out = []
    for i, (s, r) in enumerate(zip(set_ids, set_rows)):
        if r is None:
            continue
        row = gesspl[r]
        entry = {"set": i, "stats": {stat_ids[k]: v for k, v in zip(row["AdditionalStats"] or [], row["AdditionalStatsValues"] or [])}}
        damage, dot, weapon = {}, {}, {}
        for k, v in zip(row["FloatStats"] or [], row["BaseResolvedValues"] or []):
            name = stat_ids[k]
            for element in DAMAGE:
                if name.endswith(f"minimum_base_{element}_damage") or name.endswith(f"minimum_added_{element}_damage"):
                    damage.setdefault(element, [0, 0])[0] = v
                elif name.endswith(f"maximum_base_{element}_damage") or name.endswith(f"maximum_added_{element}_damage"):
                    damage.setdefault(element, [0, 0])[1] = v
                elif name == f"base_{element}_damage_to_deal_per_minute":
                    dot[element] = v
                elif m := re.fullmatch(rf"(?:main|off)_hand_weapon_(minimum|maximum)_{element}_damage", name):
                    weapon.setdefault(element, [0, 0])[m[1] == "maximum"] = v
                else:
                    continue
                break
            else:
                entry["stats"].setdefault(name, v)
        if damage:
            entry["damage"] = damage
        if dot:
            entry["dot"] = dot
        if weapon:
            entry["weapon"], entry["critical"] = weapon, row["AttackCritChance"]
        elif row["AttackCritChance"] and "replace_main_hand_unarmed_attack_stats_with_nothing_type" in [stat_ids[k] for k in stat_sets[s]["ImplicitStats"] or []]:   # an attack with no base damage of its own (Blood Nova)
            entry["critical"] = row["AttackCritChance"]
        if row["BaseMultiplier"]:
            entry["multiplier"] = row["BaseMultiplier"]
        if row["SpellCritChance"]:   # the client's base_spell_critical_strike_chance (0x1421cb723)
            entry["spellCritical"] = row["SpellCritChance"]
        out.append(entry)
    return out


def gem_sets(stat_sets, stat_ids, set_ids):
    """The effect's stat sets' constant part (K0): Id, implicit stat flags and constant stats, in record order; of a further
    set also "ignores", the main set's stats and flags it does not inherit (IgnoredStats)."""
    out = []
    for s in set_ids:
        st = stat_sets[s]
        out.append({"id": st["Id"], "flags": [stat_ids[k] for k in st["ImplicitStats"] or []],
                    "stats": {stat_ids[k]: v for k, v in zip(st["ConstantStats"] or [], st["ConstantStatsValues"] or [])},
                    **({"ignores": [stat_ids[k] for k in st["IgnoredStats"]]} if s != set_ids[0] and st["IgnoredStats"] else {})})
    return out


def quality_stats(rows, stat_ids, alternative=False):
    """GrantedEffects row -> [[Stats Id, thousandths a percent of quality, the stat sets it applies to]]: an empty
    ApplyToStatSets is the skill as a whole, its main set here. alternative: the AltStats, which count beside them with the
    Gemling Legionnaire's Advanced Thaumaturgy ("Gem Quality grants Socketed Skills an additional effect")."""
    stats, values, sets = ("AltStats", "AltStatValuesPermille", "AltApplyToStatSets") if alternative else ("Stats", "StatsValuesPermille", "ApplyToStatSets")
    return {r["GrantedEffect"]: [[stat_ids[s], v, r[sets] or [0]] for s, v in zip(r[stats], r[values])]
            for r in rows if r[stats]}


def stat_set_row(stat_rows, by_set, stat_set, level):
    """The GrantedEffectStatSetsPerLevel row of a stat set at a level: the level's own, else the only row the set has (Hydra's
    fixed level; Ice Nova's second set, which has one row for all 40 levels). None when neither is there, never a guess
    between several. The client reads a row for every set of the effect (0x142b4b4e0), so a set left out ends it."""
    row = stat_rows.get((stat_set, level))
    only = by_set.get(stat_set, [])
    return only[0] if row is None and len(only) == 1 else row


def required_levels(progression, actor_levels):
    """The character level a gem needs at each level its item may have, [[gem level, character level], ...]: the
    ItemExperiencePerLevel Level of its ItemExperienceType, or where that is 0 the granted effect's ActorLevel at that
    level, cut to a whole number (the client's 0x14290a450 on build 27491293)."""
    return [[level, wanted if wanted > 0 else int(actor_levels.get(level, 0))] for level, wanted in sorted(progression.items())]


def inherent_gold(prices):
    """{SkillGems row: [price at skill level 1, 2, ...]} from GoldInherentSkillPricesPerLevel: what a skill adds to the
    base gold of an item that carries it. The server indexes the list by level, so the levels must run from 1 without a gap."""
    by_skill = {}
    for r in prices:
        by_skill.setdefault(r["Skill"], {})[r["Level"]] = r["Price"]
    for skill, levels in by_skill.items():
        if sorted(levels) != list(range(1, len(levels) + 1)):
            raise ValueError(f"GoldInherentSkillPricesPerLevel: levels {sorted(levels)} of skill {skill}")
    return {skill: [levels[n] for n in sorted(levels)] for skill, levels in by_skill.items()}


def main():
    bases, gems, effects = dat.table("BaseItemTypes"), dat.table("SkillGems"), dat.table("GrantedEffects")
    skill_types = [t["Id"] for t in dat.table("ActiveSkillType")]
    experience = experience_lists(dat.table("ItemExperiencePerLevel"))
    gesspl = dat.table("GrantedEffectStatSetsPerLevel")
    gem_effects, active = dat.table("GemEffects"), dat.table("ActiveSkills")
    actions = dat.table("ActionTypes")
    per_level, gepl_rows = {}, dat.table("GrantedEffectsPerLevel")
    for r in gepl_rows:
        per_level.setdefault(r["GrantedEffect"], {})[r["Level"]] = r["_row"]
    cost_types = [c["Id"] for c in dat.table("CostTypes")]
    stat_rows, multipliers, level_stats = {}, {}, {}
    stat_ids = [s["Id"] for s in dat.table("Stats")]
    gessp_rows = dat.table("GrantedEffectStatSetsPerLevel")
    for r in gessp_rows:
        stat_rows[(r["StatSet"], r["GemLevel"])] = r["_row"]
        multipliers[r["_row"]] = r["BaseMultiplier"]
        level_stats[r["_row"]] = {stat_ids[k]: v for k, v in zip(r["AdditionalStats"] or [], r["AdditionalStatsValues"] or [])}
    by_set = {}
    for (stat_set, _), index in stat_rows.items():
        by_set.setdefault(stat_set, []).append(index)

    def set_row(stat_set, level):
        return stat_set_row(stat_rows, by_set, stat_set, level)

    stat_sets = dat.table("GrantedEffectStatSets")
    minion_types = dat.table("MinionType")
    minion_levels = {r["GemLevel"]: r["MinionLevel"] for r in dat.table("MinionGemLevelScaling")}
    requirements = dat.table("ActiveSkillWeaponRequirement")

    def shot(row, level):
        """A crossbow ammo gem's shot (GemEffects AdditionalGrantedEffects: Load Fragmentation Rounds loads, the
        FragmentationRoundsPlayer effect fires) at a level: its GrantedEffects row and Id, GEPL row, GESSPL rows and
        combat values, with the shot's "speed"; and the bolts a load gives (the load's base_number_of_crossbow_bolts) and
        the load's time ("loadMs", the load effect's CastTime)."""
        e2 = effects[row]
        gepl2 = per_level.get(row, {}).get(level)
        sets2 = [stat_rows.get((e2["StatSet"], level)), *(set_row(s, level) for s in e2["AdditionalStatSets"] or [])]
        if gepl2 is None or sets2[0] is None:
            return None
        v = combat(stat_sets, stat_ids, multipliers, [e2["StatSet"], *(e2["AdditionalStatSets"] or [])], sets2, level_stats)
        v["attackMs"] = added_attack_ms(v, gepl_rows[gepl2])
        v.update(attack_skill(e2, None, gepl_rows[gepl2], skill_types, requirements)[0])
        return {"effect": row, "id": e2["Id"], "gepl": gepl2, "rows": [s for s in sets2 if s is not None], **v}

    def meta_stats(extras):
        """What a meta gem's support effect gives the skills socketed in it: its constants, its flags as 1."""
        out = {}
        for extra in extras or []:
            s = stat_sets[effects[extra]["StatSet"]]
            given = [stat_ids[k] for k in (s["ConstantStats"] or []) + (s["ImplicitStats"] or [])]
            # The meta gems that trigger by energy, and those whose totem, visage or image uses the socketed skills.
            if effects[extra]["IsSupport"] and {"generic_ongoing_trigger_1_maximum_energy_per_Xms_total_cast_time", "skill_used_by_totem",
                                                "skill_invocation_energy_cost_per_X_ms_of_base_attack_time", "is_mantra_illusion_skill"} & set(given):
                out.update({stat_ids[k]: 1 for k in s["ImplicitStats"] or []})
                out.update({stat_ids[k]: v for k, v in zip(s["ConstantStats"], s["ConstantStatsValues"])})
        return {"meta": out} if out else {}

    progressions = {}
    for r in dat.table("ItemExperiencePerLevel"):
        progressions.setdefault(r["ItemExperienceType"], {})[r["ItemCurrentLevel"]] = r["Level"]
    inherent = inherent_gold(dat.table("GoldInherentSkillPricesPerLevel"))
    skills, triggered = [], []
    quality = quality_stats(dat.table("GrantedEffectQualityStats"), stat_ids)
    more_quality = quality_stats(dat.table("GrantedEffectQualityStats"), stat_ids, alternative=True)
    by_effect = {e["Id"]: e["_row"] for e in effects}
    for g in [*gems, *TRIGGERED]:
        if isinstance(g, str):
            shown = active[effects[by_effect[g]]["ActiveSkill"]]["DisplayedName"]
            base = {"Id": g, "_row": 0, "Name": shown, "HASH32": 0}
            fx = {"GrantedEffect": by_effect[g], "AdditionalGrantedEffects": [], "GemTags": []}
            g = collections.defaultdict(int, {"GemEffects": [0]})
            into = triggered
        else:
            base = bases[g["BaseItemType"]]
            if not base["Id"].casefold().startswith(GEM_PATHS) or not g["GemEffects"]:
                continue
            fx = gem_effects[g["GemEffects"][0]]
            into = skills
        if fx["GrantedEffect"] is None:
            continue
        e = effects[fx["GrantedEffect"]]
        kind = gem_kind(g, e)
        skill = active[e["ActiveSkill"]] if e["ActiveSkill"] is not None else None
        levels = []
        for level, gepl in sorted(per_level.get(e["_row"], {}).items()):
            # The main set only for an effect of one level (Hydra): a set without the level's own row makes no gem level.
            sets = [set_row(e["StatSet"], level) if len(per_level[e["_row"]]) == 1 else stat_rows.get((e["StatSet"], level)),
                    *(set_row(s, level) for s in e["AdditionalStatSets"] or [])]
            if sets[0] is None:
                continue
            rows = [s for s in sets if s is not None]
            values = combat(stat_sets, stat_ids, multipliers, [e["StatSet"], *(e["AdditionalStatSets"] or [])], sets, level_stats)
            values["attackMs"] = added_attack_ms(values, gepl_rows[gepl])
            # The skill's own attack time instead of the weapon's (the client's active_skill_base_attack_time_override).
            if gepl_rows[gepl].get("AttackTime"):
                values["attackTimeMs"] = gepl_rows[gepl]["AttackTime"]
            values.update(attack_skill(e, skill, gepl_rows[gepl], skill_types, requirements)[0])
            bolts = level_stats.get(sets[0], {}).get("base_number_of_crossbow_bolts") or next(
                (v for k, v in zip(stat_sets[e["StatSet"]]["ConstantStats"] or [], stat_sets[e["StatSet"]]["ConstantStatsValues"] or [])
                 if stat_ids[k] == "base_number_of_crossbow_bolts"), 0)
            for extra in fx["AdditionalGrantedEffects"] or []:
                if bolts and (s := shot(extra, level)) is not None:
                    values["shot"] = {**s, "bolts": bolts, "loadMs": e["CastTime"]}
                    break
            # The mana a use costs: GrantedEffectsPerLevel CostAmounts for the effect's CostTypes "Mana" (Unearth 7 at
            # level 1); the server spends it on each use.
            # (Its own name: this loop once reused `kind` and wrote a cost type's index as the gem's kind.)
            values.update(costs(cost_types, e["CostTypes"], gepl_rows[gepl]["CostAmounts"]))
            for cost_type, amount in zip(e["CostTypes"] or [], gepl_rows[gepl]["CostAmounts"] or []):
                if cost_type is not None and cost_types[cost_type] == "Ward" and amount:
                    values["ward"] = amount
                # What a channel costs while it goes on, a minute: {"Mana": 526}, or a share of the maximum {"ManaPercent": 60}.
                elif cost_type is not None and cost_types[cost_type].endswith("PerMinute") and amount:
                    values.setdefault("perMinute", {})[cost_types[cost_type][:-len("PerMinute")]] = amount
                elif cost_type is not None and cost_types[cost_type] == "ES" and amount:
                    values["energyShield"] = amount   # Blessing of Lunaris
                # Shares of a pool, at once: in whole percent.
                elif cost_type is not None and "Percent" in cost_types[cost_type] and amount:
                    values.setdefault("percentCosts", {})[cost_types[cost_type]] = amount
            if e["IsSupport"]:
                values["support"] = support(stat_sets, stat_ids, e["StatSet"], gepl_rows[gepl])
            # The skill engine's values (K0): cooldown, stored uses, spirit, attack speed and each stat set's level part.
            p = gepl_rows[gepl]
            for key, column in (("cooldownMs", "Cooldown"), ("uses", "StoredUses"), ("spirit", "Reservation"),
                                ("attackSpeed", "AttackSpeedMultiplier")):
                if p[column]:
                    values[key] = p[column]
            # The main stat set's own attack speed, which the client's non_skill_attack_speed_+%_final multiplies in too.
            own = dict(zip((stat_ids[k] for k in stat_sets[e["StatSet"]]["ConstantStats"] or []),
                           stat_sets[e["StatSet"]]["ConstantStatsValues"] or [])).get("supplementary_stat_container_attack_speed_+%_final")
            if own:
                values["attackSpeed"] = round((100 + values.get("attackSpeed", 0)) * (100 + own) / 100) - 100
            # What a meta gem's support effect gives the skills socketed in it at this level.
            meta = {}
            for extra in fx["AdditionalGrantedEffects"] or []:
                if effects[extra]["IsSupport"]:
                    s = stat_sets[effects[extra]["StatSet"]]
                    if effects[extra]["Id"] == "SupportFerociousRoarPlayer":      # the socketed warcry's area is a constant
                        meta.update({stat_ids[k]: v for k, v in zip(s["ConstantStats"] or [], s["ConstantStatsValues"] or [])})
                    meta.update(level_stats.get(stat_rows.get((effects[extra]["StatSet"], level)), {}))
            if meta:
                values["meta"] = meta
            values["sets"] = level_sets(stat_sets, stat_ids, gesspl, [e["StatSet"], *(e["AdditionalStatSets"] or [])], sets)
            if not e["IsSupport"]:
                all_stats = k3_values(values, e, stat_sets, stat_ids, level_stats.get(sets[0], {}), gepl_rows[gepl],
                                      gessp_rows[sets[0]])
            else:
                all_stats = {}
            # Ravenous Swarm and Skittering Stone name no minion level; that it is the other minion gems' is inferred.
            if e["MinionType"] is not None or "display_minion_monster_type" in all_stats or e["Id"] == "RavenousSwarmPlayer" or e["Id"].startswith("TriggeredSkitteringStone"):
                minion(values, level, minion_types[e["MinionType"]] if e["MinionType"] is not None else None,
                       minion_levels, stat_ids, stat_sets[e["StatSet"]], level_stats.get(sets[0], {}))
            levels.append([level, gepl, rows, values])
        if not levels:
            continue
        into.append({"id": base["Id"], "row": base["_row"], "name": base["Name"], "hash": base["HASH32"],
                       "skillGemsRow": g["_row"], "gemEffectsRow": g["GemEffects"][0],
                       "colour": g["GemColour"], "kind": kind, "gemType": g["GemType"], "minLevel": g["MinLevelReq"],
                       "strength": g["StrengthRequirementPercent"], "dexterity": g["DexterityRequirementPercent"],
                       "intelligence": g["IntelligenceRequirementPercent"], "tags": fx["GemTags"] or [],
                       # A triggered effect is no gem: nothing to require (its row 0 is another gem's).
                       **({"requiredLevels": required_levels(
                           progressions.get(g["ItemExperienceType"], {}),
                           {level: gepl_rows[row]["ActorLevel"] for level, row in per_level.get(e["_row"], {}).items()})}
                          if into is skills else {}),
                       "effect": {"row": e["_row"], "id": e["Id"], "hash": e["HASH32"],
                                  "activeSkill": skill and skill["Id"], "skillName": skill and skill["DisplayedName"],
                                  # The skill's action in the client (its +0x44): ActionTypes HASH16.
                                  "action": actions[skill["ActionType"]]["_1"] if skill and skill["ActionType"] is not None else 0,
                                  # The Actor's skill record of such an effect has a minion list.
                                  "minion": e["MinionType"] is not None,
                                  **({"minionType": e["MinionType"]} if e["MinionType"] is not None else {}),
                                  # The skill engine's (K0): cast time, ActiveSkillTypes, the weapon requirement row
                                  # (ActiveSkillWeaponRequirement) and the stat sets' constant part.
                                  "castMs": e["CastTime"] or 0,
                                  # When the client's action spends the skill's use (ActiveSkills +0x152, copied to the action's
                                  # +0x150 and resolved by 0x141c25860; PORTING-POE2.md, "When a cooldown starts").
                                  "cooldownAt": (skill and skill["_40"]) or 0,
                                  # GrantedEffects +0x9b / +0x9f / +0xa3 (bosses.py): skill_behaviour_variation,
                                  # skill_art_variation and damage_hit_effect_index, which the client reads from the record.
                                  **({"variations": [e["SkillID"] or 0, e["_22"] or 0, e["_23"] or 0]}
                                     if e["SkillID"] or e["_22"] or e["_23"] else {}),
                                  "types": [skill_types[t] for t in (skill and skill["ActiveSkillTypes"]) or []],
                                  "weapon": skill and skill["WeaponRequirements"],
                                  # The ShapeShiftForms row it is used in; Stormhunt has it without the type Shapeshift.
                                  **({"form": skill["ShapeShiftForm"]} if skill and skill["ShapeShiftForm"] else {}),
                                  "sets": gem_sets(stat_sets, stat_ids, [e["StatSet"], *(e["AdditionalStatSets"] or [])])},
                       **attack_skill(e, skill, gepl_rows[levels[0][1]], skill_types, requirements)[1],
                       **({"quality": quality[e["_row"]]} if e["_row"] in quality else {}),
                       **({"altQuality": more_quality[e["_row"]]} if e["_row"] in more_quality else {}),
                       **meta_stats(fx["AdditionalGrantedEffects"]),
                       "tier": g["CraftingLevel"],
                       # Type 0 is the server's default (Poe2Gems.RegularExperience).
                       **({"experience": experience[g["ItemExperienceType"]]}
                          if kind != "support" and g["ItemExperienceType"] and g["ItemExperienceType"] in experience else {}),
                       **({"inherentGold": inherent[g["_row"]]} if into is skills and g["_row"] in inherent else {}),
                       "levels": levels})
    tiers = {r["BaseItemType"]: r["Tier"] for r in dat.table("UncutGems")}
    uncut = []
    for b in bases:
        if not b["Id"].startswith(PREFIXES) or "Uncut" not in b["Id"]:
            continue
        kind = "support" if "Support" in b["Id"] else ("spirit" if "Reservation" in b["Id"] else "skill")
        uncut.append({"id": b["Id"], "row": b["_row"], "name": b["Name"], "hash": b["HASH32"], "tier": tiers.get(b["_row"], 0), "kind": kind})
    starting = [{"character": c["Id"], "gem": c["StartSkillGem"], "gemId": bases[c["StartSkillGem"]]["Id"]}
                for c in dat.table("Characters") if c["StartSkillGem"] is not None]
    # The skills the client gives a character by what the hands hold (CharacterMeleeSkills): [main hand, off hand, gem rows].
    # The hands are WieldableClasses rows, 0 an empty one and 30 any other; the first gem is the default attack.
    item_of = {s["skillGemsRow"]: s["row"] for s in skills}
    weapon_attacks = [[r["MainHand"], r["OffHand"], [item_of[g] for g in r["SkillGems"] if g in item_of]]
                      for r in dat.table("CharacterMeleeSkills")]
    # A talisman's basic attack by the form chosen for it (CharacterShapeShiftBasicSkills, by row): Maul, Shred, Rend.
    form_attacks = [item_of.get(r["Skill"], -1) for r in dat.table("CharacterShapeShiftBasicSkills")]
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as f:
        f.write('{"skills":[\n' + ",\n".join(" " + json.dumps(s, separators=(",", ":"), ensure_ascii=False) for s in skills)
                + '\n],"uncut":[\n' + ",\n".join(" " + json.dumps(u, separators=(",", ":"), ensure_ascii=False) for u in uncut)
                + '\n],"triggered":[\n' + ",\n".join(" " + json.dumps(s, separators=(",", ":"), ensure_ascii=False) for s in triggered)
                + '\n],"starting":[\n' + ",\n".join(" " + json.dumps(s, separators=(",", ":")) for s in starting)
                + '\n],"weaponAttacks":' + json.dumps(weapon_attacks, separators=(",", ":"))
                + ',"formAttacks":' + json.dumps(form_attacks, separators=(",", ":")) + "}\n")
    print(f"{len(skills)} gems, {len(uncut)} uncut, {len(starting)} starting -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    main()
