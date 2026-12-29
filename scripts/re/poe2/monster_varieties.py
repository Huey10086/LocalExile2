"""Writes data/poe2/monster-varieties.json: the PoE2 monster varieties the area captures place, with the components the
client deserializes for them (PORTING-POE2.md, wave 20).

    python scripts/re/poe2/monster_varieties.py ["G:/SteamLibrary/steamapps/common/Path of Exile 2/Bundles2"]

- The varieties: every `Metadata/Monsters/...` type in data/walkability/*.objects.json (scripts/walkmaps/poe2_walkmap.py),
  every member of the MonsterPacks rows and every Bosses variety of each Act 1 area (ACT1) and captured area, that is an Id of Data/Balance/MonsterVarieties.datc64 (row size 1030: Id +0, BaseMonsterTypeIndex +72, both
  strings). The client registers "<Id>@<level>" (S->C 0x21) and builds the object from the base type's .ot.
- The components: ot_components.py's merge of the variety's own .ot, or of its base type's and the ones its InheritsFrom
  column adds (load_varieties): the .ot chain (Positioned first, then the sections parent-first, a name
  keeping its first place; client blocks are not deserialized), checked live on CourtGuardZombie (14 components).
- The StateMachine's shared states: define_shared_state and PoE2's define_shared_checkpoint_state, in .ot order, and how
  many define_shared_timer entries it has ("sharedTimers": Viper Napuatzi's combat_style_cooldown); the client throws
  unless both counts match the type.
- The variety's combat columns (dat.py): Name, LifeMultiplier, DamageMultiplier, ExperienceMultiplier (percent),
  AttackSpeed (ms), Minimum/MaximumAttackDistance, MovementSpeed, ObjectSize (wave 22) with
  "secondarySize", "targetingSize" and "pushiness" (the rest of its body on the client), MaxAgroRange, ModelSizeMultiplier
  (the actor scale the melee range and swing offsets scale by: Poe2AnimationClock.MeleeRange) and its
  MonsterTypes DamageSpread (wave 23), Evasion, Armour and EnergyShieldFromLife (evasionRatio, armourRatio, energyShieldRatio: the
  client's monster_base_dex_ratio, monster_base_str_ratio and monster_base_int_ratio).
- A player's minion's (MINIONS) own defences and critical chance:
  "resistances" (its MonsterResistances rows summed: fire, cold, lightning, chaos) and "critical" (1/100 %:
  its attack effect's SpellCritChance when that is a spell, else MonsterVarieties AttackCrit).
- Its attack (wave 23): the first GrantedEffects entry, with its GrantedEffectsPerLevel and
  GrantedEffectStatSetsPerLevel rows by level ([level, GEPL row, GESSPL row]; the monster takes the highest level
  not above its own).
- contactMs: when its swing reaches the target, in ms from the start of the attack: the middle of the melee trail
  (MeleeTrailEventType, time to end_time) of the clips its .act gives the Melee key, averaged over them and its .ao
  files (the client picks one clip per swing). PoE2's rigs carry no "contact" event; the trail is the swing. Left out
  when the files say nothing.
- ranged (wave 45): its first monster projectile skill (ActiveSkills monster_projectile_*) whose projectile resolves
  (the stat set's monster_projectile_variation -> MonsterProjectileAttack / MonsterProjectileSpell -> Projectiles):
  {"effect", "levels" (as attackLevels), "projectile" (Projectiles Id), "speed" (ProjectileSpeed, units/s), "radius"
  (CollisionRadius), "useTarget" (UseTargetLocation: it flies to its target point, else its whole range),
  "actionDistance" (spell_maximum_action_distance_+%), "minion" (a MinionType), "releaseMs" (the
  "contact" event of the clips its .act gives the effect's Animation key), "contactsMs" (every contact event, when the
  clips have several and all the same ones: each releases a volley), "active", "stats", "flags", "types", "skillId",
  "artVariation", "hitEffect" (as monster_skills.py: what the skill's record must carry for the client to fire),
  "multiplier", "spell" (monster_skills.py's: its damage), "part": {"id", "active", "multiplier", "spell"} (when it has
  base_deal_no_damage: the part it triggers that has the damage, as Poe2MonsterSkills.MoveOf takes a kit's)}. attackMinion: the melee effect has a
  MinionType.
- beast (a monster Tame Beast can catch) and spectre (one Bind Spectre can bind): its HASH16, by which the gem item names it;
  tamedAs: the variety the companion or spectre is instead (SpectreOverrides).
- totem: a totem's attack (TOTEMS), which uses the player's weapon: its "radius" (units), "speedMultiplier"
  (AttackSpeedMultiplier, percent), "multipliers" ([level, BaseMultiplier]) and "types" (its ActiveSkillTypes); the
  multipliers and its attackLevels are by the minion level of the gem level (MinionGemLevelScaling).

It also writes data/poe2/default-monster-stats.json: DefaultMonsterStats by level (row = level - 1), the base life,
damage, experience, accuracy, evasion and armour the variety's multipliers scale, and AllyLife and MinionDamage, which
take the place of the life and the damage for a player's minion.

Files come from the Steam bundles through scripts/re/poe2/steamdump and are cached in Tools/re/out/poe2.
"""
import glob
import re
import json
import os
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, os.path.dirname(HERE))
import ot_components  # noqa: E402  (parse and merge of .ot files)
import dat  # noqa: E402  (.datc64 tables with the community schema)
import extractor  # noqa: E402
from bosses import record_variations  # noqa: E402
from monster_skills import SELF_STARTED, spell_damage, words  # noqa: E402
from room_monster_names import FIGHTERS  # noqa: E402

BUNDLES = sys.argv[1] if len(sys.argv) > 1 else dat.BUNDLES
CACHE = dat.CACHE
OUT = os.path.join(REPO, "data", "poe2", "monster-varieties.json")
LEVELS_OUT = os.path.join(REPO, "data", "poe2", "default-monster-stats.json")
PACKS_OUT = os.path.join(REPO, "data", "poe2", "monster-packs.json")
LATER_OUT = os.path.join(REPO, "data", "poe2", "monster-varieties-later.json")
LATER_PACKS_OUT = os.path.join(REPO, "data", "poe2", "monster-packs-later.json")
ENDGAME_OUT = os.path.join(REPO, "data", "poe2", "monster-varieties-endgame.json")
ENDGAME_PACKS_OUT = os.path.join(REPO, "data", "poe2", "monster-packs-endgame.json")
STRONGBOX_OUT = os.path.join(REPO, "data", "poe2", "monster-varieties-strongbox.json")
STRONGBOX_PACKS_OUT = os.path.join(REPO, "data", "poe2", "monster-packs-strongbox.json")
# The monsters of the three chieftains' tests in the Halls of the Dead (G4_4_2; src/GameServer.Core/World/Poe2ArenaTests.cs):
# in no pack of the area, nor are the last three, the ambush in the church of Arastas (G4_8b). RiptideWave is a skill's own object.
TRIALS = ["Metadata/Monsters/LeagueAncestral/Standalone" + t for t in (
    "Ngamahu/FirebreatherStandalone", "Ngamahu/CalderaRavagerStandalone", "Ngamahu/BlackbarkDemolisherStandalone",
    "Tasalio/SpearfisherStandalone", "Tasalio/RiptideStandalone", "Tasalio/TrawlerStandalone_",
    "Tawhoa/Boar/TawhoaBoarStandalone", "Tawhoa/Tuatata/TawhoaTuataraStandalone",
    "Tawhoa/MedicineWoman/TawhoaMedicineWomanStandalone__")] + [
    "Metadata/Monsters/TwilightOrderSoldiers/TwilightOrderSoldier_ChurchAmbush",
    "Metadata/Monsters/TwilightOrderSoldiers/TwilightOrderOfficer_ChurchAmbush",
    "Metadata/Monsters/TwilightOrderSorceror/TwilightOrderSorcererChurchAmbush"]
# The local Sekhemas room plan uses explicit placements. Campaign packs never select these five guards.
SEKHEMAS_GUARDS = ["Metadata/Monsters/" + kind + "SanctumTrial" for kind in (
    "DemonSpiders/MeleeSpider", "SerpentClanMonster/SerpentClan1", "RisenArbalest",
    "SaltGolem/SaltGolemNoEmerge", "SerpentClanMonster/SerpentClanCaster")]
# The rares a room places by a named point, "rare:", "rare-" or "rarenoname:" and the variety's Id, and the Feral Mutt of the
# Ogham Farmlands' dog encounter (Poe2ArenaTests.cs). In no pack. A list: finding them reads every .arm of Metadata/Terrain.
NAMED_RARES_ACT1 = ["Metadata/Monsters/" + t for t in (
    "BansheeRemake/WitchHutBanshee", "Wraith/WraithSpookyFireLANDMARK", "Werewolves/Conquerors/WerewolfProwlerLANDMARK",
    "RabidFeralDogMonster/RabidDog", "RabidFeralDogMonster/RabidDogLargeFarmlands",
    # The Dryadic Ritual of the Hunting Grounds, as well.
    "LeagueRitual/DryadFaction/RootMonster/TwigMonsterCasterRitual_", "LeagueRitual/DryadFaction/RootMonster/RootBehemoth",
    # The Sanguar Acolyte that the Blood Basin of G1_8 calls (vampire_landmark.arm; the coffin's .ot preloads her).
    "Conquerors/Vampire/AssassinConquerorsRARE",
    # The burning pigs of Ogham Village (G1_13_2: ExplodingPigSpawner on its tiles; the client's TableMonsterSpawners, row 114; one recorded on 28 Dec 2026).
    "KaruiBoar/ExplosivePigOnFire")]
NAMED_RARES_LATER = ["Metadata/Monsters/" + t for t in (
    "Mutewind/MutewindWomanSpearCorrodedEliteRareName", "BoneCultists/BoneCultists_Savage/BoneCultistSavageLANDMARK",
    "BoneCultists/OgTheMangler/OgTheManglerLandmarkRare", "VultureZombie/GrimdropGrappleclawCold",
    "VultureZombie/GrimdropGrappleclawLightning", "BoneCultists/BoneCultist_Zealots/LocustMaster/LocustMasterofLelagLengLANDMARK",
    "FarudinMiniboss/FarudinCorpseStriderEmergeLANDMARK_", "VaalSavage/CannibalTribeGiantLandmarkNamed",
    "VaalSavage/CannibalTribeShamanLandmarkNamed", "AntCarrierMonster/AntCarrierLANDMARK__",
    "VaalSavage/VaalSavageShamanLandmarkNamed", "MushroomFungus/MushroomFungusPurple", "SaltGolem/SaltGolemSulphiteMiniboss",
    "SaltGolem/SaltGolemVolcanicMiniboss", "ParasiteMonsters/OctopusParasiteRareEncounter", "SawBone/Chattersaw",
    "Pirates/Oriath/PirateCannonRARE", "LieutenantArcher/LieutenantArcher_Rare_",
    "TumourMonsters/Spiders/BabyTumourSpiderUndercroftRARE", "TwilightOrder/Headmaster/HeadmasteroftheNine",
    "TwilightOrder/TwilightOrderNighthawkAssassin/ProcessionAssassinRare", "CockroachMan/CockroachManRare",
    "Dominatrix/DominatrixBlueflame", "StatueSculptor/StatueSculptor", "BlackGuardCleric/SinWorshipper",
    "TwigMonsters/DredgeFiendBlightRARE", "BeehiveBehemoth/FungusBehemothRARE",
    "ParasiteMonsters/BlightedParasiteMonster/BlightedParasite", "Painter/PainterRARE",
    "LeagueAncestral/Chieftains/Akoya/JadeAkoyaRare",
    # What two of the encounters of Poe2ArenaTests.cs bring: Omniphobia at Journey's End, the nests on the Cisterns' Waterwheel.
    "LeagueAffliction/JourneyEndAfflictionDemonBoss", "SewersMonsterCockroach/SewerCockroachNest")]
NAMED_RARES_MAPS = ["Metadata/Monsters/StatueSculptor/StatueSculptor", "Metadata/Monsters/Pirates/Oriath/PirateCannonRARE"]
# The minions the player's skills summon: Unearth's Bone Crawler (GrantedEffects UnearthPlayer, MinionType
# SkeletalConstruct), and those of the other minion skills (Poe2MinionSkills.cs: Raise Zombie, the eight Skeletal
# gems, Summon Infernal Hound, Raging Spirits, Spirits of Solerai), and Living Lightning.
MINIONS = ["Metadata/Monsters/SkeletalConstruct/BoneConstructPlayerSummoned",
           "Metadata/Monsters/LeagueExpeditionNew/PlayerSummoned/WardboundMinionPlayerSummoned",
           "Metadata/Monsters/LeagueExpeditionNew/PlayerSummoned/OctopusParasitePlayerSummoned",
           "Metadata/Monsters/Zombies/PlayerSummoned/PlayerSummonedZombie_",
           # Raise Husk's (MinionType HuskMinion; the unique wand Grasp of Undeath triggers it).
           "Metadata/Monsters/Zombies/PlayerSummoned/PlayerSummonedHusk",
           "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonWarriorPlayerSummoned",
           "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonReaverPlayerSummoned",
           "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonBrutePlayerSummoned_",
           "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonArcherPlayerSummoned",
           "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonFrostMagePlayerSummoned",
           "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonStormMagePlayerSummoned_",
           "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonArsonistPlayerSummoned",
           "Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonClericPlayerSummoned_",
           "Metadata/Monsters/Hellhound/HellhoundPlayerSummoned",
           "Metadata/Monsters/RagingSpirit/RagingSpiritPlayerSummoned",
           "Metadata/Monsters/RagingSpirit/SpiritOfSoleraiPlayerSummoned",
           # The Living Lightning supports' (TriggeredLivingLightningAttackPlayer).
           "Metadata/Monsters/Monsters/LivingLightningPlayerSummoned",
           # The Skittering Stone supports' (MinionType HatchingElemental; no table joins them, the name does).
           "Metadata/Monsters/Bugbot/BugbotRockyNoEmergePlayerSummoned",
           # Doedre's Undoing's Witchtoads.
           "Metadata/Monsters/UniqueItemMonsters/DoedresUndoingToad/DoedreExplodingToad",
           "Metadata/Monsters/Totems/ShockwaveTotem", "Metadata/Monsters/Totems/ChargeDetonator",
           # The Disciple of Varashta's djinns and corpse beetles.
           "Metadata/Monsters/MarakethWaterDjinn/WaterDjinn", "Metadata/Monsters/MarakethTimeDjinn/FireDjinn",
           "Metadata/Monsters/MarakethSamdDjinn/SandDjinn", "Metadata/Monsters/Monsters/CorpseBeetlePlayerSummoned",
           # Nightmare's demonic Shades (NightmarePlayer, MinionType DemonShade).
           "Metadata/Monsters/DemonShade/NightmareDemonShadePlayerSummoned",
           # The ballistas (their shots are the gems' own: gems.json).
           "Metadata/Monsters/Totems/UpwardBallista", "Metadata/Monsters/Totems/GrenadeTotem",
           "Metadata/Monsters/Totems/DarkEffigyTotem_",
           "Metadata/Monsters/Totems/FlameEffigyTotem",
           # Spiralling Conspiracy's flock (MinionType TangmazuDaemon).
           "Metadata/Monsters/Daemon/TangmazuRavensDaemon/TangmazuRavensDaemon",
           # The Artillery Squad of the Tactician's Supporting Fire (MinionType ArtilleryDaemon).
           "Metadata/Monsters/Daemon/ArtilleryPlayer/SummonArtilleryDaemon",
           # The offerings' spikes ("Offering Skills are themselves damageable Minions").
           "Metadata/Monsters/OfferingSpike/PainOfferingSpike", "Metadata/Monsters/OfferingSpike/BoneOfferingSpike",
           "Metadata/Monsters/OfferingSpike/PowerOfferingSpike",
           # The companions with a monster of their own (MinionType PackleaderCompanion, WolfCompanion, HyenaCompanion,
           # WerewolfCompanion, CompanionBear, MistRaven, RhoaMount,
           # CompanionAnimatedWeapon).
           "Metadata/Monsters/UniqueItemMonsters/AzmerianPackleader/PackleaderWolfMinion",
           "Metadata/Monsters/Wolves/WolfCompanionPlayerSummoned",
           "Metadata/Monsters/HyenaMonster/HyenaCompanionPlayerSummoned",
           "Metadata/Monsters/Werewolves/WerewolfCompanionPlayerSummoned",
           "Metadata/Monsters/CompanionBear/CompanionBearPlayerSummoned",
           "Metadata/Monsters/UniqueItemMonsters/MistRavenCompanion/MistRavenCompanion",
           "Metadata/Monsters/RhoaPlayerSummoned/RhoaPlayerSummoned",
           "Metadata/Monsters/AnimatedItem/AnimatedWeaponPlayerSummoned",
           # Demon Magus and Keeper of the Flame.
           "Metadata/Monsters/SummonedChayulaClone",
           "Metadata/Monsters/Companions/DemonMagusPlayerSummoned",
           "Metadata/Monsters/Companions/SpiritVessel",
           # The totems that use socketed skills (ActiveSkills SkillTotemId 15, 26 and 27 in SkillTotemVariations).
           "Metadata/Monsters/Totems/SlamTotem",
           "Metadata/Monsters/Totems/SpellTotem",
           "Metadata/Monsters/Totems/GrenadeTotem",
           # Ravenous Swarm's (MinionType RavenousSwarm).
           "Metadata/Monsters/Daemon/RavenousSwarmPlayer/RavenousSwarmPlayerSummoned",
           # Nightmare's demonic Shades (NightmarePlayer, MinionType DemonShade).
           "Metadata/Monsters/DemonShade/NightmareDemonShadePlayerSummoned",
           # The Squire (MinionType MercenaryCompanion): no skill of its own, it fights with its weapon.
           "Metadata/Monsters/Companions/SquirePlayerSummoned"]
# A totem's own attack: MonsterVarieties gives it none.
# The effect is the gem effect's namesake (ShockwaveTotemPlayer: ShockwaveTotemQuakePlayer, skill_used_by_totem).
TOTEMS = {"Metadata/Monsters/Totems/ShockwaveTotem": "ShockwaveTotemQuakePlayer",
          "Metadata/Monsters/Totems/DarkEffigyTotem_": "DarkEffigyProjectilePlayer",
          "Metadata/Monsters/Totems/FlameEffigyTotem": "FlameEffigyProjectilePlayer"}
# A demon Shade's likewise (skill_used_by_demon_shade), but with its own damage; the multiplier is in gems.json "triggered".
DEMONS = {"Metadata/Monsters/DemonShade/NightmareDemonShadePlayerSummoned": "NightmareStrikePlayer"}
COMBAT = ["Name", "LifeMultiplier", "DamageMultiplier", "ExperienceMultiplier", "AttackSpeed", "MinimumAttackDistance",
          "MaximumAttackDistance", "MovementSpeed", "ObjectSize", "MinAgroRange", "MaxAgroRange", "ModelSizeMultiplier"]
LEVEL_FIELDS = {"MonsterLife": "life", "Damage": "damage", "Experience": "experience", "Accuracy": "accuracy",
                "Evasion": "evasion", "Armour": "armour", "LeechResistance": "leechResistance",
                "RareUniqueLeechResistance": "rareLeechResistance",
                "AllyLife": "allyLife", "MinionDamage": "minionDamage",
                "AltLife2": "lightStunDamage"}  # the schema's name is wrong: the client reads it (+0x38) as inherent_light_stun_damage_+%_final
VARIETIES = "Data/Balance/MonsterVarieties.datc64"
ROW_SIZE, ID, BASE_TYPE = 1046, 0, 72  # 1.0.0: a 16-byte column at the end (0.5.5h: 1030)


def cached(path):
    return os.path.join(CACHE, path.replace("/", "_"))


def fetch(paths):
    todo = [p for p in paths if not os.path.exists(cached(p)) and not os.path.exists(cached(p) + ".missing")]
    if not todo:
        return
    os.makedirs(CACHE, exist_ok=True)
    for line in extractor.dump(BUNDLES, CACHE, todo):
        if line.endswith(": not found"):
            open(cached(line[:-len(": not found")]) + ".missing", "w").close()


def varieties():
    """MonsterVarieties Id -> (row, base type)."""
    fetch([VARIETIES])
    d = open(cached(VARIETIES), "rb").read()
    n = struct.unpack_from("<I", d, 0)[0]
    var = d.index(b"\xbb" * 8)
    if (var - 4) != n * ROW_SIZE:
        raise SystemExit(f"{VARIETIES}: {n} rows of {(var - 4) / max(n, 1)} bytes, expected {ROW_SIZE}")

    def text(row, field):
        p = var + struct.unpack_from("<Q", d, 4 + row * ROW_SIZE + field)[0]
        e = p
        while d[e:e + 2] != b"\0\0":
            e += 2
        return d[p:e].decode("utf-16le")

    return {text(i, ID): (i, text(i, BASE_TYPE)) for i in range(n)}


def load_varieties(ids, table=None):
    """The parsed .ot files of these MonsterVarieties Ids, each Id among them as the client builds it: from its own .ot,
    or from its base type with the types its InheritsFrom column adds (ot_components.register). The additions matter for
    what the client reads: GoblinBuffBase gives a goblin the shared state drum_buff."""
    rows = {r["Id"]: r for r in table or dat.table("MonsterVarieties")}
    parents = {i: [rows[i]["BaseMonsterTypeIndex"]] + [p.strip() for p in rows[i]["InheritsFrom"] or []] for i in ids}
    files = load(set(ids) | {p for ps in parents.values() for p in ps if p})
    for i in ids:
        ot_components.register(files, i, parents[i])
    return files


def load(types):
    """Parsed .ot files of the types and their extends chains."""
    files, frontier = {}, sorted(set(types))
    while frontier:
        fetch([p + ".ot" for p in frontier])
        nxt = []
        for p in frontier:
            f = cached(p + ".ot")
            if not os.path.exists(f):
                continue
            with open(f, "rb") as source:
                b = source.read()
            try:
                text = b.decode("utf-16") if b[:2] in (b"\xff\xfe", b"\xfe\xff") else b.decode("utf-8")
            except UnicodeDecodeError as exc:
                raise ValueError(
                    f"Cannot read {p}.ot as {exc.encoding} at byte {exc.start}. "
                    "Check that the bundle index and data files match, then use a fresh cache."
                ) from exc
            files[p] = ot_components.parse(text)
            nxt += [e for e in files[p]["extends"] if e != "nothing" and e not in files]
        frontier = sorted(set(nxt))
    return files


MELEE = re.compile(r'\bMelee\s*=\s*"([^"]+)"')
ANIMATIONS = re.compile(r"\banimations\s*=\s*'(.*?)'", re.S)


def read_text(path):
    """A cached file as text: UTF-16 with or without a byte order mark (.ao, .act), else UTF-8."""
    f = cached(path)
    if not os.path.exists(f):
        return None
    b = open(f, "rb").read()
    if b[:2] in (b"\xff\xfe", b"\xfe\xff"):
        return b.decode("utf-16")
    return b.decode("utf-16-le") if len(b) > 3 and b[1] == 0 and b[3] == 0 else b.decode("utf-8", "replace")


def melee_trails(ao):
    """{clip: (start ms, end ms)} of the melee trails the .ao chain sets, the child's first."""
    return {clip: (e["time"] * 1000, e["end_time"] * 1000) for clip, e in clip_events(ao, "MeleeTrailEventType").items()
            if "end_time" in e}


def contacts(ao):
    """{clip: ms} of the first "contact" event (StandardEventType) of each clip the .ao chain sets, the child's first:
    where a projectile leaves (the Vile Imp's projectile_01: 896 ms)."""
    return {clip: e["time"] * 1000 for clip, e in clip_events(ao, "StandardEventType", "contact").items()}


def all_contacts(ao):
    """{clip: [s, ...]} of every "contact" event of each clip the .ao chain sets, the child's first."""
    return {clip: [e["time"] for e in events]
            for clip, events in clip_events(ao, "StandardEventType", "contact", every=True).items()}


def clip_events(ao, kind, name=None, every=False):
    """{clip: the first event of that type (and name), or the list of them with every} of the clips the .ao chain sets,
    the child's first."""
    trails, seen, todo = {}, set(), [ao]
    while todo:
        path = todo.pop(0)
        if not path or path in seen:
            continue
        seen.add(path)
        fetch([path])
        text = read_text(path)
        if text is None:
            continue
        if (m := ANIMATIONS.search(text)):
            try:
                for clip in json.loads(m.group(1)):
                    events = [e for e in clip.get("events") or []
                              if e.get("type") == kind and (name is None or e.get("name") == name) and "time" in e]
                    if events:
                        trails.setdefault(clip["name"], events if every else events[0])
            except (ValueError, TypeError, KeyError, AttributeError):
                print(f"warning: {path}: unreadable animations list", file=sys.stderr)
        todo += [p if p.endswith(".ao") else p + ".ao" for p in ot_components.extends_of(text)]
    return trails


def act_clips(variety, key):
    """The clips the variety's .act files give an animation key (its first, top-level assignment: a stance's own
    comes later)."""
    clips, pattern = [], re.compile(r"\b" + re.escape(key) + r'\s*=\s*"([^"]+)"')
    for act in variety["ACTFiles"] or []:
        fetch([act])
        if (m := pattern.search(read_text(act) or "")):
            clips += [c.strip() for c in m.group(1).split(",") if c.strip()]
    return clips


def contact_ms(variety):
    """The middle of the Melee clips' trails (ms), averaged, or None."""
    clips = act_clips(variety, "Melee")
    middles = [(start + end) / 2 for ao in variety["AOFiles"] or [] for clip, (start, end) in melee_trails(ao).items()
               if clip in clips]
    return round(sum(middles) / len(middles)) if middles else None


def release_ms(variety, key):
    """When a projectile skill's shot leaves (ms): the "contact" event of the clips the .act gives the skill's animation
    key (GrantedEffects Animation: the Vile Imp's sling is Snipe = projectile_01, contact at 896 ms), averaged, or
    None."""
    clips = act_clips(variety, key)
    times = [t for ao in variety["AOFiles"] or [] for clip, t in contacts(ao).items() if clip in clips]
    return round(sum(times) / len(times)) if times else None


def contacts_ms(variety, key):
    """Every "contact" event (ms) of the clips the .act gives an animation key, when there are several and all those
    clips have the same ones, else None (which clip plays is not known here)."""
    clips = act_clips(variety, key)
    found = {tuple(round(t * 1000) for t in sorted(times)) for ao in variety["AOFiles"] or []
             for clip, times in all_contacts(ao).items() if clip in clips}
    return list(found.pop()) if len(found) == 1 and len(next(iter(found))) > 1 else None


def pack_entries(columns):
    """{MonsterPacks row: [[variety id, weight], ...]}."""
    entries = {}
    for r in dat.table("MonsterPackEntries"):
        if r["MonsterPacksKey"] is not None and r["MonsterVarietiesKey"] is not None and r["Weight"] > 0:
            entries.setdefault(r["MonsterPacksKey"], []).append([columns[r["MonsterVarietiesKey"]]["Id"], r["Weight"]])
    return entries


def pack_row(r, entries, columns, weight):
    """A MonsterPacks row as packs() describes it."""
    row = {"id": r["Id"], "min": r["MinCount"], "max": r["MaxCount"], "entries": entries, "weight": weight, "upgrade": bool(r["_18"])}
    if r["BossMonsters"] and r["BossMonsterSpawnChance"] > 0:
        row["leader"] = {"chance": r["BossMonsterSpawnChance"], "count": max(1, r["BossCount"]),
                         "varieties": [columns[v]["Id"] for v in r["BossMonsters"]]}
    if r["AdditionalMonsters"]:
        row["additional"] = [[columns[v]["Id"], n] for v, n in zip(r["AdditionalMonsters"], r["AdditionalCounts"]) if n > 0]
    return row


def strongbox_packs():
    """{group: rows}: the packs that guard strongboxes (StrongboxPacks), by the number they share. What picks a group is
    not in the client."""
    columns = dat.table("MonsterVarieties")
    entries, rows, out = pack_entries(columns), dat.table("MonsterPacks"), {}
    for s in dat.table("StrongboxPacks"):
        if s["MonsterPack"] is not None:
            row = pack_row(rows[s["MonsterPack"]], entries.get(s["MonsterPack"], []), columns, 1)
            if places_monsters(row):
                out.setdefault(str(s["Id"]), []).append(row)
    return out


def endgame_pack_links():
    """Map area IDs to the pack rows referenced directly by EndgameMaps.

    Keep areas with no forward links for the reverse WorldAreas lookup and boss index.
    Use the same non-town topology check as the Gateway. Row zero is a valid pack.
    """
    world = dat.table("WorldAreas")
    count = len(dat.table("MonsterPacks"))
    links = {}
    for entry in dat.table("EndgameMaps"):
        i = entry["WorldArea"]
        if i is None or not 0 <= i < len(world):
            continue
        area = world[i]
        if area["IsTown"] or not area["Topologies"] or not area["Id"]:
            continue
        links.setdefault(area["Id"], set()).update(
            p for p in entry["MonsterPacks"] or [] if p is not None and 0 <= p < count)
    return links


def packs(areas, links=None):
    """{area: [{"id", "min", "max", "entries": [[variety id, weight], ...], "weight", "leader", "additional",
    "upgrade"}]}: the MonsterPacks rows of each captured area, which the real server spawns over the level (the level
    generation places none of them). Besides the members (MinCount-MaxCount, each an entry by weight; PORTING-POE2.md,
    wave 66):
    - weight: the row's weight in this area (+0x39, one i32 per WorldAreas entry, or one for all);
    - leader: {"chance" (BossMonsterSpawnChance, percent), "count" (BossCount), "varieties" (BossMonsters)}, or absent;
    - additional: [[AdditionalMonsters variety, AdditionalCounts count], ...], members every pack of the row has. A row
      with MinCount and MaxCount 0 is these alone (G1-mudgolem, G1-brambleburrower: one big monster). Left out: such a
      row without them (G4-bloodclanharpooner) and one with a PackFormation (the patrols), whose members the tables do
      not settle;
    - upgrade: the bool at +0xa6, false on the big single monsters, patrols and formations (Mud Golem, Bramble
      Burrower, the Two-Headed Titan, the Vaal guard patrols, the expedition elites): taken as "can be magic or rare".
    An endgame map's rows are the ones EndgameMaps MonsterPacks lists for it (MapBloomingField: chaos-bloomserpent); of them
    MonsterPacks WorldAreas names only the hub, so they come from there, beside the rows that name the map itself (the
    unique maps')."""
    world = {r["Id"]: i for i, r in enumerate(dat.table("WorldAreas"))}
    columns = dat.table("MonsterVarieties")
    entries = pack_entries(columns)
    out = {}
    for area in areas:
        if area not in world:
            continue
        rows = []
        direct = links.get(area, ()) if links else ()
        for i, r in enumerate(dat.table("MonsterPacks")):
            where = r["WorldAreas"] or []
            reverse = world[area] in where
            if not reverse and i not in direct:
                continue
            weights = r["_8"] or []
            # A direct reference can use a single shared weight. Never index a different area's weight.
            if not reverse and len(set(weights)) > 1:
                continue
            row = pack_row(r, entries.get(i, []), columns,
                           weights[where.index(world[area])] if reverse and len(weights) == len(where) else weights[0] if weights else 1)
            if r["MaxCount"] > 0 or r["PackFormation"] is None:
                rows.append(row)
        rows = [r for r in rows if places_monsters(r)]
        if rows:
            out[area] = rows
    return out


def places_monsters(row):
    """Whether the pack row has members to place: random ones, or with MaxCount 0 its additional ones."""
    return bool(row["entries"] if row["max"] > 0 else row.get("additional"))


def members(row):
    """Every variety a pack row can place: its entries, its leaders and its additional members."""
    return [v for v, _ in row["entries"]] + row.get("leader", {}).get("varieties", []) + [v for v, _ in row.get("additional", [])]


# The areas the server serves (Poe2Areas.Act1): their packs and bosses come from the game data, so an area the server
# generates without a capture (wave 65/76) still gets its MonsterPacks (wave 66, extended 2026-11-29).
ACT1 = ["G1_town", "G1_1", "G1_2", "G1_3", "G1_4", "G1_5", "G1_6", "G1_7", "G1_8", "G1_9", "G1_10", "G1_11", "G1_12",
        "G1_13_1", "G1_13_2", "G1_14", "G1_15"]


def later_campaign_areas():
    """The campaign areas past Act 1 that GameServer.Data's Poe2Campaign.IsLaterCampaign serves: G2_… to G9_… and the
    interludes' P1_…, and the way to the Well of Souls (Abyss_Intro, Abyss_Hub), with topologies, not an act's world map, a map or a hideout (wave 90)."""
    import re
    return {r["Id"] for r in dat.table("WorldAreas") if re.match(r"^((G[2-9]|P\d+)_|Abyss_(Intro|Hub)$)", r["Id"]) and "WorldMap" not in r["Id"]
            and r["Topologies"] and not r["IsMapArea"] and not r["IsHideout"]}


# The sub-areas whose level is part of another area's (Plunder's Point holds the Deserted Post: Poe2DesertedPost.cs): their
# MonsterPacks rows are written under their own Id.
SUB_AREAS = ["ExpeditionSubArea_Kalguur_Act4"]


def bosses(areas):
    """The varieties of each area's WorldAreas Bosses column (its unique bosses, wave 66): written as varieties so the
    server can create them where the level or a boss script places them. Not the "[DNT-UNUSED] Dog Trader", an NPC that
    cannot die and stands in as the boss of maps the game does not offer (MapInferno, MapVaalVillage)."""
    columns = dat.table("MonsterVarieties")
    out = set()
    for a in dat.table("WorldAreas"):
        if a["Id"] in areas:
            out |= {columns[v]["Id"] for v in a["Bosses_MonsterVarietiesKeys"] or []
                    if not (columns[v]["Name"] or "").startswith("[DNT-UNUSED]")}
    return out


# What the Red Vale's obelisks call (RustKingQuestChestDaemon_'s five GeometryTriggerRustKingDaemonSummon rows, effect RustKingSummonSkeleton; the kinds as
# recorded on the official server on 27 Dec 2026, the data has no link to them).
OBELISK_SOLDIERS = ["Metadata/Monsters/SkeletonSoldier/Rusted/RustedSoldier" + kind for kind in ("OneHandSwordQuest", "OneHandSwordShieldQuest", "BowQuest")]

# Who stands at Freythorn's ritual altars, the league's own varieties (recorded on the official server on 28 Dec 2026; Poe2RitualAltars.cs).
RITUAL_GUARDS = ["Metadata/Monsters/LeagueRitual/HumanoidFaction/CrazedCannibalPicts/Pict" + kind
                 for kind in ("BigMale_", "FemaleBow", "FemaleDaggerDagger", "FemaleStaff", "MaleAxe", "MaleAxeShield")]
# and what the ritual at one of them makes besides
RITUAL_GUARDS += ["Metadata/Monsters/LeagueRitual/HumanoidFaction/PitifulFabrications/Canopy/PitifulFabrication0" + n for n in "12"]


# What Lachlann's calls bring beside the varieties his skills name (his wife's ghost that hunts the player, the two children of the surge), the souls of
# Draven's and Asinia's fights: recorded on the official server on 28 Dec 2026, no table links them.
RECORDED_HELPERS = ["Metadata/Monsters/BitterGuy/BitterGuyWifeGhost", "Metadata/Monsters/BitterGuy/BitterGuyChild1Surge_",
                    "Metadata/Monsters/BitterGuy/BitterGuyChild2Surge", "Metadata/Monsters/SummonedPhantasm/HusbandWifeSpirits",
                    # what bursts out of the fungal spawners and the pits of the Rotten Druid's swamp (their .ot preloads it)
                    "Metadata/Monsters/Daemon/FungalBurstDaemon"]
# The tormented spirit of the Stag: the one that flees, the daemon in the monster it enters, the stag that one calls.
TORMENTED = ["Metadata/Monsters/TormentedSpirits/" + n for n in ("TormentedSpiritoftheStagVividIntro", "TormentedSpiritoftheStagVivid",
                                                                 "TormentedSpiritoftheStagVividPossesedDaemon", "Stag/SpiritStag")]


def boss_varieties():
    """The bosses of every area that is not a map (WorldAreas Bosses_MonsterVarietiesKeys) and the varieties their
    fights hand over to (bosses.py's EXTRA_VARIETIES), so the boss framework can create them (wave 75). A type the
    server cannot write is still listed here; the Gateway leaves it out with a note."""
    import bosses
    columns = dat.table("MonsterVarieties")
    out = {columns[b]["Id"] for a in dat.table("WorldAreas") if not a["IsMapArea"] for b in a["Bosses_MonsterVarietiesKeys"] or []}
    return sorted(out | set(bosses.EXTRA_VARIETIES) | set(OBELISK_SOLDIERS) | set(RITUAL_GUARDS) | set(RECORDED_HELPERS) | set(TORMENTED))


def boss_adds():
    """The monsters the bosses summon or hand over to, so the Gateway can place them dormant with their boss (wave 75;
    live 2026-12-01: "RottenWolfHagSummonedDead not in data/poe2/monster-varieties.json: Beira of the Rotten Pack cannot
    summon it", and no Act 1 boss had any add): each boss skill's alternate_minion (SummonedSpecificMonsters Id ->
    MonsterVarietiesKey; Beira's SSMCarrionCroneRaiseWolves 1051 -> RottenWolfHagSummonedDead) from bosses.json
    (every non-map and map boss), and every MonsterVarieties Id the boss scripts name (src/.../Instance/Bosses/*.cs: their Adds and
    second stages; a summon the .ais drives, such as the Rust King's soldiers, has no data link)."""
    columns = dat.table("MonsterVarieties")
    by_ssm = {r["Id"]: r for r in dat.table("SummonedSpecificMonsters")}
    out = set()
    for name in ("bosses.json",):
        path = os.path.join(REPO, "data", "poe2", name)
        if not os.path.exists(path):
            continue
        for boss in json.load(open(path, encoding="utf-8")).get("bosses", []):
            for s in boss.get("skills", []):
                ssm = by_ssm.get((s.get("stats") or {}).get("alternate_minion"))
                if ssm and ssm["MonsterVarietiesKey"] is not None:
                    out.add(columns[ssm["MonsterVarietiesKey"]]["Id"])
                # A move_daemon skill's daemon (its MoveDaemon row's monster: Beira's MDCarrionCroneWave), which the
                # server creates and moves.
                if (s.get("daemon") or {}).get("variety"):
                    out.add(s["daemon"]["variety"])
    return out | boss_script_monsters()


def boss_script_monsters():
    """The MonsterVarieties Ids the boss scripts name. An installed server has no sources: empaquetar.ps1 leaves the list
    next to this file."""
    scripts = os.path.join(REPO, "src", "GameServer.Core", "Protocol", "Instance", "Bosses")
    if not os.path.isdir(scripts):
        return set(json.load(open(os.path.join(HERE, "boss-script-monsters.json"), encoding="utf-8")))
    return {m for f in glob.glob(os.path.join(scripts, "*.cs"))
            for m in re.findall(r'"(Metadata/Monsters/[^"]+)"', open(f, encoding="utf-8").read())}


def tameable(row):
    """Whether Tame Beast takes the variety: a MonsterCategories Beast (row 4), not one marked NotSpectre (that this
    column holds for beasts too is ours)."""
    return row["MonsterCategory"] == 4 and not row["NotSpectre"]


def bindable(row, without):
    """Whether Bind Spectre takes the variety: not one marked NotSpectre, nor one whose SpectreOverrides row names no spectre
    (that an empty one means none is inferred)."""
    return not row["NotSpectre"] and row["_row"] not in without


# What an essence's modifier brings to the monster in the crystal (Mods MonsterMetadata of the Essences rows' MonsterMod): the one recorded on the official server
# (once, 28 Dec 2026, 1.0.1: the Lesser Essence of Ice, whose modifier and the plain one's name the same monster).
ESSENCE_HELPERS = {"Metadata/Monsters/EssenceModDaemons/MonsterEssenceModCold1"}


def mod_helpers():
    """The invisible monsters that magic and rare monsters' modifiers bring (Mods MonsterMetadata of the monster domain's prefixes and
    suffixes that can spawn; monster_mods.py writes the same as "monster")."""
    from monster_mods import KINDS, MONSTER_DOMAIN
    helpers = {m["MonsterMetadata"] for m in dat.table("Mods") if m["Domain"] == MONSTER_DOMAIN and m["GenerationType"] in KINDS
               and m["MonsterMetadata"] and any(w > 0 for w in m["SpawnWeight_Values"])}
    # The monsters their skills' SpawnObject objects become (the object's .ot names them: Volatile Plants' TreeVolatileSpawner).
    effects, rows, misc = dat.table("GrantedEffects"), {r["Id"]: r for r in dat.table("SpawnObject")}, dat.table("MiscObjects")
    spawn = next(i for i, r in enumerate(dat.table("ActiveSkills")) if r["Id"] == "spawn_object")
    objects = {misc[k]["EffectVirtualPath"] + ".ot" for v in dat.table("MonsterVarieties") if v["Id"] in helpers for g in v["GrantedEffects"] or []
               if effects[g]["ActiveSkill"] == spawn and effects[g]["SkillID"] in rows for k in rows[effects[g]["SkillID"]]["MiscObjects"] or []}
    dat.fetch(sorted(objects))
    from animation_clips import read_text
    texts = [read_text(o) or "" for o in sorted(objects)]
    # Lightning Mirage's clones, one of each class (Monsters/Clone/<class>LightningClone): no table links them to the helper, but only
    # they have the modifier's own skills.
    clones = {v["Id"] for v in dat.table("MonsterVarieties") if any(effects[g]["Id"] == "GSMonsterModLightningMirageAOE" for g in v["GrantedEffects"] or [])}
    return helpers | ESSENCE_HELPERS | clones | {m for t in texts for m in re.findall(r'preload_monster_variety\s*=\s*"([^"]+)"', t)}


# What Act 1's rooms place besides: the three dead guards of Clearfell's campsite, the guards of the Conquerors league at its bridge and at the supply
# camps, and what comes out of the Mud Burrow's walls (Poe2RoomSpawners.cs; all recorded on the official server on 27 Dec 2026).
ROOMS_ACT1 = {"Metadata/Monsters/" + n for n in ("Zombies/CourtGuardZombieAxe", "Zombies/CourtGuardZombieUnarmed",
    "Conquerors/Encounters/CourtGuardsClearfell", "Conquerors/Encounters/CourtGuards", "MudGolem/MudGolemWetEncased1",
    # supply_camps.py's: the rare of the Grelwood's supply camp, and the archers of the Red Vale's skeleton camp.
    "Werewolves/WerewolfProwlerRedConquerors", "Conquerors/Encounters/CourtGuardArcher")}

# Dead monsters a room places (room_monsters.py's DEAD).
ROOM_CORPSES = {"Metadata/Monsters/Wolves/RottenWolfDead"}


def main():
    captures = glob.glob(os.path.join(REPO, "data", "walkability", "*.objects.json"))
    placed = {o["type"] for f in captures for o in json.load(open(f, encoding="utf-8")) if o["type"].startswith("Metadata/Monsters/")}
    # Every Act 1 area, with or without a capture, and any other captured area.
    areas = sorted(set(ACT1) | {os.path.basename(f).rsplit("_seed", 1)[0] for f in captures})
    # POE2_LATER_ACTS=1 (wave 90, opt-in: the default output is unchanged) adds every campaign area past Act 1 the Gateway
    # serves with Game_POE2_LATER_ACTS=1 (Poe2Campaign.IsLaterCampaign), for their packs and bosses.
    # Wave 99: the result then goes to monster-varieties-later.json and monster-packs-later.json (a superset of the Act 1
    # files, read by the Gateway only with Game_POE2_LATER_ACTS=1), and default-monster-stats.json is not rewritten.
    later = os.environ.get("POE2_LATER_ACTS") == "1"
    # POE2_ENDGAME=1: only the endgame maps' packs and bosses, to monster-varieties-endgame.json and
    # monster-packs-endgame.json, read by the Gateway with Game_POE2_ENDGAME=1. What the map bosses summon is in Act 1's file.
    endgame = os.environ.get("POE2_ENDGAME") == "1"
    # POE2_STRONGBOX=1: only the packs that guard strongboxes, by group instead of area, to monster-varieties-strongbox.json
    # and monster-packs-strongbox.json, read by the Gateway unless Game_POE2_STRONGBOXES=0.
    strongbox = os.environ.get("POE2_STRONGBOX") == "1"
    if later and endgame:
        raise ValueError("Generate later campaign and endgame indexes in separate steps")
    out_path, packs_path = ((STRONGBOX_OUT, STRONGBOX_PACKS_OUT) if strongbox else (ENDGAME_OUT, ENDGAME_PACKS_OUT) if endgame else (LATER_OUT, LATER_PACKS_OUT) if later
                            else (OUT, PACKS_OUT))
    links = None
    if endgame:
        links = endgame_pack_links()
        areas = sorted(links)
    elif later:
        areas = sorted(set(areas) | later_campaign_areas() | set(SUB_AREAS))
    area_packs = strongbox_packs() if strongbox else packs(areas, links)
    in_areas = {variety for rows in area_packs.values() for r in rows for variety in members(r)} | (set() if strongbox else bosses(areas))
    placed = sorted(in_areas if strongbox else in_areas | set(NAMED_RARES_MAPS) if endgame else placed | in_areas | ROOM_CORPSES | ROOMS_ACT1 | set(MINIONS) | set(boss_varieties()) | boss_adds() | mod_helpers()
                    | set(NAMED_RARES_ACT1) | set(TRIALS + SEKHEMAS_GUARDS + NAMED_RARES_LATER if later else ())
                    | ({"Metadata/Monsters/" + n for n in FIGHTERS} if later else set()))
    table = varieties()
    wanted = [t for t in placed if t in table]
    columns = dat.table("MonsterVarieties")
    # What a tamed beast comes back as, when it is not the monster itself (SpectreOverrides).
    ids = {table[t][0]: t for t in table}
    spectres = {ids[r["Monster"]]: ids[r["Spectre"]] for r in dat.table("SpectreOverrides")
                if r["Monster"] in ids and r["Spectre"] in ids}
    without = {r["Monster"] for r in dat.table("SpectreOverrides") if r["Spectre"] is None}
    wanted += sorted({spectres[t] for t in wanted if t in spectres and (tameable(columns[table[t][0]]) or bindable(columns[table[t][0]], without))} - set(wanted))
    files = load_varieties(wanted, columns)
    types = dat.table("MonsterTypes")
    effects, per_level, stat_sets = dat.table("GrantedEffects"), {}, {}
    for i, r in enumerate(dat.table("GrantedEffectsPerLevel")):
        per_level.setdefault(r["GrantedEffect"], []).append((r["Level"], i))
    level_rows = dat.table("GrantedEffectStatSetsPerLevel")
    for i, r in enumerate(level_rows):
        stat_sets.setdefault(r["StatSet"], {})[r["GemLevel"]] = i

    active = dat.table("ActiveSkills")
    stat_ids = [r["Id"] for r in dat.table("Stats")]
    skill_types = [r["Id"] for r in dat.table("ActiveSkillType")]
    set_rows = dat.table("GrantedEffectStatSets")
    projectile_rows = dat.table("Projectiles")
    animations = [r["Id"] for r in dat.table("Animation")]
    # A monster projectile skill's projectile: its stat set's constant monster_projectile_variation is the Id of a
    # MonsterProjectileAttack row (ActiveSkills monster_projectile_weapon*) or MonsterProjectileSpell row
    # (monster_projectile_spell), whose Projectile is the Projectiles row (the Vile Imp's UrchinSlingProjectile: 1001 ->
    # MonsterProjectileAttack 157 -> Projectiles 1086 SlingUrchinProjectile). It resolves for 584 of the 585 such skills.
    # 1.0's stat sets no longer have the constant: the Id is the effect's SkillID there (all 725 such skills resolve).
    variations = {"attack": {r["Id"]: r["Projectile"] for r in dat.table("MonsterProjectileAttack")},
                  "spell": {r["Id"]: r["Projectile"] for r in dat.table("MonsterProjectileSpell")}}

    def skill_of(effect):
        a = effects[effect]["ActiveSkill"]
        return active[a]["Id"] if a is not None else ""

    def constant(effect, stat):
        s = effects[effect]["StatSet"]
        if s is None:
            return None
        names = [stat_ids[k] for k in set_rows[s]["ConstantStats"] or []]
        return set_rows[s]["ConstantStatsValues"][names.index(stat)] if stat in names else None

    def row_of(stat_set, level):
        sets = stat_sets.get(stat_set, {})
        return sets.get(level, sets.get(min(sets), -1) if sets else -1)

    def levels_of(effect):
        # [level, GEPL row, GESSPL row, then one GESSPL row per AdditionalStatSets entry]: the Actor's skill record
        # carries a stat-set reference and a stats list for each; the Vile Imp's combo melee has five, and its record
        # without them stopped the client on entering Clearfell (live 2026-11-29).
        extra = effects[effect]["AdditionalStatSets"] or []
        return [[level, gepl, row_of(effects[effect]["StatSet"], level), *[row_of(s, level) for s in extra]]
                for level, gepl in sorted(per_level.get(effect, []))]

    def projectile_of(effect):
        kind = "spell" if skill_of(effect) == "monster_projectile_spell" else "attack"
        variation = constant(effect, "monster_projectile_variation")
        p = variations[kind].get(effects[effect]["SkillID"] if variation is None else variation)
        return projectile_rows[p] if p is not None else None

    def record_of(effect):
        """What the skill's record carries of its own (monster_skills.py's fields): without the projectile count and the
        variation the client fires nothing."""
        e, a = effects[effect], active[effects[effect]["ActiveSkill"]]
        out = {"active": a["Id"]}
        types = [t for t in (a["ActiveSkillTypes"] or []) + (e["AddedActiveSkillTypes"] or [])
                 if t not in (e["ExcludedActiveSkillTypes"] or [])]
        if types:
            out["types"] = [skill_types[t] for t in sorted(set(types))]
        if e["StatSet"] is not None:
            s = set_rows[e["StatSet"]]
            if s["ConstantStats"]:
                out["stats"] = {stat_ids[k]: v for k, v in zip(s["ConstantStats"], s["ConstantStatsValues"] or [])}
            if s["ImplicitStats"]:
                out["flags"] = [stat_ids[k] for k in s["ImplicitStats"]]
        out.update(record_variations(e))
        return out

    def damage_of(effect):
        """monster_skills.py's "multiplier" and "spell" of an effect, from the first level row of its stat set."""
        s = effects[effect]["StatSet"]
        first = level_rows[row_of(s, 1)] if s is not None and row_of(s, 1) >= 0 else None
        if first is None:
            return {}
        floats = dict(zip([stat_ids[k] for k in first["FloatStats"] or []], first["FloatStatsValues"] or []))
        return {**({"multiplier": first["BaseMultiplier"]} if first["BaseMultiplier"] else {}),
                **({"spell": spell} if (spell := spell_damage(floats, set_rows[s])) else {})}

    def harmless(effect):
        s = effects[effect]["StatSet"]
        return s is not None and "base_deal_no_damage" in [stat_ids[k] for k in set_rows[s]["ImplicitStats"] or []]

    def damaging_part(shot, granted):
        """The part a harmless projectile leaves its damage to, by monster_skills.py's rules: a part has no Animation key
        and does not start itself, and belongs to the move that shares the most words of its Id (here the shot when no
        other shares more); the first with damage, or None."""
        def is_part(e):
            return effects[e]["Animation"] is None and skill_of(e) not in SELF_STARTED

        def shared(a, b):
            return len(words(effects[a]["Id"]) & words(effects[b]["Id"]))

        others = [e for e in granted if e != shot and not is_part(e)]
        for e in granted:
            if (e != shot and is_part(e) and not re.search(r"OnDeath|DeathExplode", effects[e]["Id"]) and not harmless(e)
                    and 0 < shared(shot, e) >= max((shared(o, e) for o in others), default=0) and (damage := damage_of(e))):
                return {"id": effects[e]["Id"], "active": skill_of(e), **damage}
        return None

    minion_level = {r["GemLevel"]: r["MinionLevel"] for r in dat.table("MinionGemLevelScaling")}

    def totem_attack(effect):
        stats = set_rows[effects[effect]["StatSet"]]
        radius = dict(zip([stat_ids[k] for k in stats["ConstantStats"]], stats["ConstantStatsValues"]))["active_skill_base_area_of_effect_radius"]
        levels = [r for r in levels_of(effect) if r[0] in minion_level]
        speed, sets = dat.table("GrantedEffectsPerLevel"), dat.table("GrantedEffectStatSetsPerLevel")
        skill_types, skill = dat.table("ActiveSkillType"), active[effects[effect]["ActiveSkill"]]
        return {"attackEffect": effect, "attackLevels": [[minion_level[level], *rest] for level, *rest in levels],
                "totem": {"radius": radius, "speedMultiplier": speed[levels[0][1]]["AttackSpeedMultiplier"],
                          "multipliers": [[minion_level[level], sets[gesspl]["BaseMultiplier"]] for level, _, gesspl, *_ in levels],
                          "types": [skill_types[t]["Id"] for t in skill["ActiveSkillTypes"]]}}

    def attack(row):
        if columns[row]["Id"] in TOTEMS:
            return totem_attack(next(i for i, e in enumerate(effects) if e["Id"] == TOTEMS[columns[row]["Id"]]))
        if columns[row]["Id"] in DEMONS:
            effect = next(i for i, e in enumerate(effects) if e["Id"] == DEMONS[columns[row]["Id"]])
            return {"attackEffect": effect, "attackLevels": [[minion_level[level], *rest] for level, *rest in levels_of(effect) if level in minion_level]}
        granted = columns[row]["GrantedEffects"]
        if not granted:
            return {}
        # The melee attack (ActiveSkills "melee"), not the first effect: a Vile Imp's first is its sling projectile, a
        # Fungal Zombie's its death effect, which the server then swung from 10 cells away (live 2026-11-29).
        melee = [e for e in granted if skill_of(e) == "melee"]
        # The ranged attack (wave 45): the first monster projectile skill whose projectile resolves. Its record is
        # built as the melee's (the stat sets, the minion list); the server throws it from range. A monster with no
        # melee then has only that one.
        shots = [e for e in granted if skill_of(e).startswith("monster_projectile") and projectile_of(e)]
        out = {}
        if melee or not shots:
            effect = (melee or granted)[0]
            # attackMinion: the effect has a MinionType, so its record carries the minion list (as Unearth's).
            out = {"attackEffect": effect, "attackLevels": levels_of(effect),
                   **({"attackMinion": True} if effects[effect]["MinionType"] is not None else {})}
        for e in shots[:1]:
            p = projectile_of(e)
            key = animations[effects[e]["Animation"]] if effects[e]["Animation"] is not None else None
            ranged = {"effect": e, "levels": levels_of(e), "projectile": p["Id"], "speed": p["ProjectileSpeed"],
                      "radius": p["CollisionRadius"], "useTarget": bool(p["UseTargetLocation"]),
                      "actionDistance": constant(e, "spell_maximum_action_distance_+%") or 0}
            if effects[e]["MinionType"] is not None:
                ranged["minion"] = True
            if key and (release := release_ms(columns[row], key)) is not None:
                ranged["releaseMs"] = release
                if (each := contacts_ms(columns[row], key)) is not None:
                    ranged["contactsMs"] = each
            ranged.update(record_of(e))
            ranged.update(damage_of(e))
            if harmless(e) and (part := damaging_part(e, granted)) is not None:
                ranged["part"] = part
            out["ranged"] = ranged
        return out

    resistances = dat.table("MonsterResistances")

    def ally(row, effect):
        kind = types[columns[row]["MonsterType"]]
        spell = effect is not None and effects[effect]["ActiveSkill"] is not None and "Spell" in record_of(effect).get("types", [])
        # MonsterResistances: Fire1 to Fire4 and so on are the same in every row a minion has.
        return {"resistances": [sum(resistances[r][f"{n}1"][0] for r in kind["MonsterResistances"] or [])
                                for n in ("Fire", "Cold", "Lightning", "Chaos")],
                "critical": level_rows[row_of(effects[effect]["StatSet"], 1)]["SpellCritChance"] if spell
                else round(columns[row]["AttackCrit"] * 10000)}

    rows = []
    for t in wanted:
        row, base = table[t]
        m = ot_components.merge(t, files, {})
        if m["missing"]:
            print(f"{t}: .ot missing for {', '.join(m['missing'])}", file=sys.stderr)
            continue
        rows.append({"id": t, "row": row, "components": m["components"][:m["read"]],
                     "sharedStates": [name for name, _ in m["shared_states"]],
                     **({"sharedTimers": len(m["shared_timers"])} if m["shared_timers"] else {}),
                     **({"weaponSets": True} if m["weapon_sets"] else {}),       # Stats' enable_weapon_sets (the Squire, Clone.ot)
                     # Life's corpse_usable (default true) and prevent_corpse_sinking: its creation's last byte.
                     **({"corpseUnusable": True} if m.get("life", {}).get("corpse_usable") is False else {}),
                     **({"corpseStays": True} if m.get("life", {}).get("prevent_corpse_sinking") else {}),
                     **{k[0].lower() + k[1:]: columns[row][k] for k in COMBAT},
                     "damageSpread": types[columns[row]["MonsterType"]]["DamageSpread"],
                     "evasionRatio": types[columns[row]["MonsterType"]]["Evasion"],
                     "armourRatio": types[columns[row]["MonsterType"]]["Armour"],
                     "energyShieldRatio": types[columns[row]["MonsterType"]]["EnergyShieldFromLife"], **attack(row)})
        beast = tameable(columns[row])
        spectre = bindable(columns[row], without)
        if t in MINIONS or beast or spectre or t in spectres.values():
            rows[-1].update(ally(row, rows[-1].get("attackEffect")))
        if beast:
            rows[-1]["beast"] = columns[row]["HASH16"]
        if spectre:
            rows[-1]["spectre"] = columns[row]["HASH16"]
        if (beast or spectre) and t in spectres:
            rows[-1]["tamedAs"] = spectres[t]
        if (contact := contact_ms(columns[row])) is not None:
            rows[-1]["contactMs"] = contact
        # The rest of its Positioned body (Poe2ClientReach.Body.Monster), which client 1.0 copies at 0x1421f64c0: the
        # secondary object size _109 (row +0x363), the targeting size _114 (+0x380, 0: the larger of the two sizes) and
        # the pushiness _116 (+0x385, at most 0xff).
        for key, column in (("secondarySize", "_109"), ("targetingSize", "_114"), ("pushiness", "_116")):
            if columns[row][column]:
                rows[-1][key] = min(columns[row][column], 0xff)
        # The per-object walk speed roll (Poe2MonsterSpeedRoll): the Actor draws a percent in [_75, _76] (row +0x2a4 /
        # +0x2a8, copied by 0x141da9640 to the actor data +0xc8 / +0xcc) and 0x141da1540 applies it to the walk when
        # _84 (+0x2d2) is set. Written only when the range is not empty (or the walk flag is clear).
        lo, hi = columns[row]["_75"], columns[row]["_76"]
        if lo != hi:
            rows[-1]["speedRollMin"], rows[-1]["speedRollMax"] = lo, hi
        if not columns[row]["_84"]:
            rows[-1]["speedRollWalk"] = False
        print(f"{t} (row {row}, {base}): {len(rows[-1]['components'])} components", file=sys.stderr)
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    with open(out_path, "w", encoding="utf-8") as f:
        f.write("[\n" + ",\n".join(" " + json.dumps(r, separators=(",", ":")) for r in rows) + "\n]\n")
    print(f"{len(rows)} varieties -> {out_path}", file=sys.stderr)
    if not later and not endgame and not strongbox:
        levels = [{"level": i + 1, **{v: r[k] for k, v in LEVEL_FIELDS.items()}} for i, r in enumerate(dat.table("DefaultMonsterStats"))]
        with open(LEVELS_OUT, "w", encoding="utf-8") as f:
            f.write("[\n" + ",\n".join(" " + json.dumps(r, separators=(",", ":")) for r in levels) + "\n]\n")
        print(f"{len(levels)} levels -> {LEVELS_OUT}", file=sys.stderr)
    written = {r["id"] for r in rows}
    for rows_of in area_packs.values():
        for r in rows_of:
            r["entries"] = [e for e in r["entries"] if e[0] in written]
            if "leader" in r:
                r["leader"]["varieties"] = [v for v in r["leader"]["varieties"] if v in written]
                if not r["leader"]["varieties"]:
                    del r["leader"]
            if "additional" in r:
                r["additional"] = [a for a in r["additional"] if a[0] in written]
    left_out = sorted({v for rs in area_packs.values() for r in rs for v in members(r)} - written)
    for v in left_out:
        print(f"{v}: left out of the packs (no written variety: see the lines above)", file=sys.stderr)
    area_packs = {a: [r for r in rs if places_monsters(r)] for a, rs in area_packs.items()}
    with open(packs_path, "w", encoding="utf-8") as f:
        json.dump({a: rs for a, rs in area_packs.items() if rs}, f, indent=1)
    print(f"{sum(len(rs) for rs in area_packs.values())} packs in {len(area_packs)} areas -> {packs_path}", file=sys.stderr)
    for area in area_packs if strongbox else areas:
        print(f"  {area}: {len(area_packs.get(area, []))} packs", file=sys.stderr)


if __name__ == "__main__":
    main()
