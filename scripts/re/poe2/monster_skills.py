"""Writes data/poe2/monster-skills.json: every regular PoE2 monster's skill set and AI hints (PORTING-POE2.md, wave 96).

    python scripts/re/poe2/monster_skills.py

- The monsters: every variety of data/poe2/monster-varieties*.json (variety_files.py) that is not a boss of data/poe2/bosses.json.
  With the files of the later acts, the maps and the strongboxes there, that is more than campaign_ids gives (pack members of
  the later campaign areas): install_data.py runs this script again after the last of them.
- Per monster:
  - "immobile": the .ot chain's server `Pathfinding { immobile = true }` (the Mud Burrow's ranged larvae);
  - "mobileState": {"state", "value"}: the shared state value whose create/on script calls `SetImmobile( false )` (the larva's multistage 2);
  - "tags": the MonsterVarieties Tags that steer the AI (ranged, caster, melee, monster_barely_moves, immobile,
    monster_has_on_death_mechanic, monster_summons_adds, raises_dead, flying);
  - "skills": each GrantedEffects entry in order, as bosses.py writes a boss skill (effect, id, active, castMs, levels,
    animation, cooldownMs, multiplier, stats, flags, minion, skillId, artVariation, hitEffect), and:
    - "role": "move" (the monster starts it: its action names it), "part" (triggered by a move: no Animation key and
      not a melee, charge or dash) or "death" (its Id says OnDeath / DeathExplode: the monster AI file (.ais) that triggers it is not
      in the client's bundles, so the name is the only hint). A monster left without any move that has no cooldown starts
      its projectile without an Animation key itself when its .act has the clip the action class plays then
      (animation_clips.class_defaults), which is written as its "animation": the Runecaster's and the Runed Knight's bolts;
    - "parts": a move's triggered skills (the parts sharing the most words of their Ids with it);
    - "types": the ActiveSkillTypes Ids (the action's kind and the projectile count's type flags, Poe2ProjectileCount);
    - "projectile": {"id", "speed", "radius", "useTarget"} through monster_projectile_variation (as monster_varieties.py's
      ranged; "useTarget": the Projectiles row's UseTargetLocation: it flies to its fan point, else its whole range);
      a mortar's ("monster_mortar", "monster_mortar_attack") through its skill_behaviour_variation, the MonsterMortar
      row's Id (+ "mortar": that Id; the Flesh Larva's 1000, Metadata/Projectiles/HuhuGrubLarvaeMortar, 750 units/s;
      + "single": the row's byte +0x38, a volley of one shell);
      a monster_soulrend's through its SkillArtVariations row (art_projectile below: the Undertaker's art variation
      1000 is Metadata/Projectiles/SpiritCollectorSpirit1, 375 units/s).
      The client draws these projectiles itself from the monster's 0x1c8 (Projectile.ot: BaseEvents no_serialise);
    - "arrow": {"id", "speed", "radius", "useTarget"}: what a "melee" (the default attack) fires when the monster's
      main hand is a bow, through the same table (ActiveSkills melee is in the row "default_ranged", whose stat is
      arrow_projectile_variation: none set gives Metadata/Projectiles/DefaultArrow, 3260 units/s, radius 1);
    - "spell": {"be", "inc", "min", "max"}: the main stat set's BaseEffectiveness, DamageIncrementalEffectiveness and
      the float spell damage factors summed over the damage types (Poe2BossesLate's monster spell formula reads them), and
      "growth", its IncrementalEffectiveness, where that is not 0.1 ("inc" above 0) or 0.055 ("inc" 0); in "dot" too;
    - "dot": {"be", "inc", "perMinute": {type: factor}}: the same two columns with the stat set's float
      base_<type>_damage_to_deal_per_minute factors, a damage over time (the Undertaker's Soulrend has only this: cold
      1.0 and no hit damage);
    - "summon": {"variety", "count"}: alternate_minion's SummonedSpecificMonsters variety and
      number_of_monsters_to_summon;
    - of a skill the player commands (is_commandable_skill): "storedUses" above 1, "critical" (SpellCritChance), "lines" (stat: [[ActorLevel, value], ...], a
      straight line between them) and "more" (its additional stat sets: id, stats, flags, lines, spell);
    - "released": {"misc", "ao", "contactMs", "lengthMs", "artRadius"}: a delayed blast's effect, which the server
      places at the target when the cast reaches its contact and which detonates later (PORTING-POE2.md, "Hit timing
      from animation data", released effects). The skill's art variation is GrantedEffects +0x9f (the client copies it
      into skill_art_variation, stat 0x153, at 0x141e9696a); the DelayedBlast class's resource list 0x1413e7120 maps it
      to a MiscAnimated HASH32 (DELAYED_BLAST_ART below). Its .ao's default clip "animate" gives the detonation (its
      `contact`) and the length; MiscAnimated column 4 the radius the art is drawn for (world units);
    - "trigger" (geometry_trigger), "spawn" (spawn_object), "beam" (trigger_beam): the skill's GeometryTrigger,
      SpawnObject and TriggerBeam rows as spawned_objects.py decodes them (the objects the server creates);
    - "geometry" (geometry_attack, geometry_spell, geometry_spell_channelled): the skill's GeometryAttack row as
      geometry_attacks.py decodes it (the shape the client collects its targets in; the server's hit test).


The MonsterVarieties AISFile names the monster's AI script (.ais); those files are not in the bundles (wave 45), so use
rates, kiting and fleeing are the server's (Poe2MonsterSkills.cs documents each rule).
"""
import json
import os
import re
import sys
from pathlib import Path

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.dirname(HERE))   # ot_components.py (scripts/re), for spawned_objects
import cooldowns  # noqa: E402
import dat  # noqa: E402
from spell_growth import growth  # noqa: E402
import variety_files  # noqa: E402
import ot_components  # noqa: E402
import spawned_objects  # noqa: E402
import geometry_attacks  # noqa: E402
import projectile_art  # noqa: E402
import animation_clips  # noqa: E402
from bosses import record_variations  # noqa: E402

OUT = os.environ.get("POE2_MONSTER_SKILLS_OUT") or os.path.join(REPO, "data", "poe2", "monster-skills.json")
AI_TAGS = {"ranged", "caster", "melee", "monster_barely_moves", "immobile", "monster_has_on_death_mechanic",
           "monster_summons_adds", "raises_dead", "flying"}
TYPES = ["physical", "fire", "cold", "lightning", "chaos"]
# Kinds a monster starts itself without an Animation key (the melee plays the .act's Melee clip; the charges and dashes
# their own). Any other effect without an Animation key is triggered by a move (a "part": the crab's spike burst
# fired by its empty action, the scarecrow's slam after its leap).
SELF_STARTED = {"melee", "blade_flurry", "shield_charge", "table_charge", "dash_to_target", "dash_attack_to_target",
                "leap_slam", "despair", "temporal_chains", "enfeeble", "vulnerability"}
# The ActiveSkills kinds of the client's MonsterMortar action class (ActionTypes "MonsterMortar", id 0x8af4, registered
# at 0x141448d25 with its factory 0x14144a770 and resource list 0x141538b40).
MORTARS = {"monster_mortar", "monster_mortar_attack"}
# Word prefixes of effect Ids (the kind abbreviations) that say nothing about which move a part belongs to.
PREFIXES = {"EAA", "EAS", "GA", "GS", "DTT", "MPW", "MPS", "MPA", "SO", "CGE", "TB", "GPS", "GPA", "MAAS", "MAS", "MD",
            "EDS", "EDA", "SSM", "EG", "Empty", "Action", "Attack", "Spell", "Monster", "Triggered", "Trigger", "Impact"}


# The client's DelayedBlast resource list (0x1413e7120, preload 0x1413e72f0, registered under the ActiveSkills class name
# "DelayedBlast" by 0x1413e94e0): a jump table on skill_art_variation − 1 (0..9, cases at 0x1413e7193, …72, …51, …b4,
# …d5, …f6, 0x1413e7217, …35, …53, …71), each loading one MiscAnimated row by HASH32 (0x1423f5da0); any other variation
# the default 0x015d070d (DelayedBlastEffect). No other code names these hashes: the server spawns the effect.
DELAYED_BLAST_ART = {1: 0x11bc9a57, 2: 0x4c1eaf67, 3: 0x4c1eaf67, 4: 0xe3f96772, 5: 0x0bfd75e0, 6: 0x19c5ff6a,
                     7: 0xb93618ae, 8: 0xbb34e503, 9: 0xc79c517a, 10: 0xab846421}
DELAYED_BLAST_DEFAULT = 0x015d070d


def released_effect(art_variation, misc_by_hash):
    """A delayed blast's effect (its MiscAnimated, .ao, detonation and length), or None when its .ao has no contact."""
    import animation_clips
    row = misc_by_hash.get(DELAYED_BLAST_ART.get(art_variation, DELAYED_BLAST_DEFAULT))
    if row is None:
        return None
    clips, _, _ = animation_clips.rig(row["AOFile"])
    chain = animation_clips.ao_chain(row["AOFile"])
    default = None
    for _, t in chain:
        body = animation_clips.block(t, "AnimationController") or ""
        if m := re.search(r'\bdefault_animation\s*=\s*"([^"]+)"', body):
            default = m.group(1)
            break
    clip = (clips or {}).get(default or "")
    contact = (clip or {}).get("events", {}).get("contact")
    if not clip or not contact:
        return None
    return {"misc": row["Id"], "ao": row["AOFile"], "contactMs": contact[0], "lengthMs": clip["length"],
            "artRadius": row["_4"]}


def words(effect_id):
    return {w for w in re.findall(r"[A-Z]+(?![a-z])|[A-Z][a-z]+|[a-z]+|\d+", effect_id) if w not in PREFIXES}


def spell_damage(floats, stat_set):
    """A stat set's "spell": the float spell damage factors of its level row summed over the types, or None without."""
    lo = sum(floats.get(f"spell_minimum_base_{t}_damage", floats.get(f"spell_maximum_base_{t}_damage", 0)) for t in TYPES)
    hi = sum(floats.get(f"spell_maximum_base_{t}_damage", floats.get(f"spell_minimum_base_{t}_damage", 0)) for t in TYPES)
    return {"be": round(stat_set["BaseEffectiveness"], 4), "inc": round(stat_set["DamageIncrementalEffectiveness"], 5),
            "min": round(lo, 4), "max": round(hi, 4), **growth(stat_set)} if hi > 0 else None


def ot_text(path):
    f = dat.cached(path)
    if not os.path.exists(f):
        return None
    b = open(f, "rb").read()
    t = b.decode("utf-16") if b[:2] in (b"\xff\xfe", b"\xfe\xff") else b.decode("utf-8", "replace")
    return re.split(r"\n\s*client\s*\n", ot_components.without_comments(t))[0]   # the server part


def ot_chain(roots):
    """The server parts of the .ot extends chains of a variety's types (dat.ot_roots), the child's first."""
    out, todo, seen = [], list(reversed(roots)), set()
    while todo:
        p = todo.pop(0)
        if p in seen or p == "nothing":
            continue
        seen.add(p)
        dat.fetch([p + ".ot"])
        t = ot_text(p + ".ot")
        if t is None:
            continue
        out.append(t)
        todo += re.findall(r'^\s*extends\s+"([^"]+)"', t, re.M)
    return out


def campaign_ids(data, later):
    """(the base catalog in its original order, the pack members of the later campaign areas it lacks). main() takes every
    variety file whole (variety_files.py), which has these and the later bosses' and maps' too."""
    def read(name):
        with (data / (name + ".json")).open(encoding="utf-8") as source:
            return json.load(source)

    base = [v["id"] for v in read("monster-varieties")]
    if not later:
        return base, []
    from monster_varieties import members

    # Match Poe2MonsterPacks.WithLater: the base area's entire pack list wins on overlap.
    areas = read("monster-packs")
    wanted = {vid for area, packs in read("monster-packs-later").items() if area not in areas
              for pack in packs for vid in members(pack)}
    wanted.difference_update(base)
    extra = []
    for row in read("monster-varieties-later"):
        if row["id"] in wanted:
            extra.append(row["id"])
            wanted.remove(row["id"])
    return base, extra


def hit_shares(floats, constants):
    """Summarize a spell's damage range by type, or an attack's physical conversion."""
    weights = {}
    for t in TYPES:
        low, high = f"spell_minimum_base_{t}_damage", f"spell_maximum_base_{t}_damage"
        value = floats.get(low, floats.get(high, 0)) + floats.get(high, floats.get(low, 0))
        if value > 0:
            weights[t] = value
    if not weights:
        for t in TYPES[1:]:
            value = sum(v for k, v in constants.items() if k.endswith("physical_damage_%_to_convert_to_" + t))
            if value > 0:
                weights[t] = value
        if not weights:
            return {}
        if sum(weights.values()) < 100:
            weights["physical"] = 100 - sum(weights.values())
    total = sum(weights.values())
    shares = {t: round(100 * v / total) for t, v in weights.items()}
    shares[max(weights, key=weights.get)] += 100 - sum(shares.values())
    return shares


def main():
    base = [v["id"] for v in variety_files.load()]
    with (Path(REPO) / "data" / "poe2" / "bosses.json").open(encoding="utf-8") as source:
        bosses = {b["id"] for b in json.load(source)["bosses"]}
    mv = dat.table("MonsterVarieties")
    by_id = {r["Id"]: r for r in mv}
    roots = dat.ot_roots([by_id[vid] for vid in base if vid in by_id])
    tags = [r["Id"] for r in dat.table("Tags")]
    effects = dat.table("GrantedEffects")
    active = dat.table("ActiveSkills")
    stat_ids = [r["Id"] for r in dat.table("Stats")]
    set_rows = dat.table("GrantedEffectStatSets")
    animations = [r["Id"] for r in dat.table("Animation")]
    gepl = dat.table("GrantedEffectsPerLevel")
    gesspl = dat.table("GrantedEffectStatSetsPerLevel")
    projectiles = dat.table("Projectiles")
    soulrend = next((p for p in projectiles if p["Id"] == "Metadata/Projectiles/Soulrend"), None)
    variations = {"attack": {r["Id"]: r["Projectile"] for r in dat.table("MonsterProjectileAttack")},
                  "spell": {r["Id"]: r["Projectile"] for r in dat.table("MonsterProjectileSpell")}}
    # Row byte +0x15: its range is the hand's, else 100 cells + spell_maximum_action_distance_+% (27643583: 0x141fa5430).
    of_hand = {r["Id"]: bool(r["_3"]) for r in dat.table("MonsterProjectileAttack")}
    mortar_rows = {r["Id"]: r for r in dat.table("MonsterMortar") if r["Projectile"] is not None}
    mortars = {k: r["Projectile"] for k, r in mortar_rows.items()}
    skill_types = [r["Id"] for r in dat.table("ActiveSkillType")]
    summoned = {r["Id"]: mv[r["MonsterVarietiesKey"]]["Id"] for r in dat.table("SummonedSpecificMonsters")
                if r["MonsterVarietiesKey"] is not None}
    misc_by_hash = {r["HASH32"]: r for r in dat.table("MiscAnimated")}
    art_projectile = projectile_art.resolver(stat_ids)
    per_level, stat_sets = {}, {}
    for i, r in enumerate(gepl):
        per_level.setdefault(r["GrantedEffect"], []).append((r["Level"], i))
    for i, r in enumerate(gesspl):
        stat_sets.setdefault(r["StatSet"], {})[r["GemLevel"]] = i

    def row_of(stat_set, level):
        sets = stat_sets.get(stat_set, {})
        return sets.get(level, sets.get(min(sets), -1) if sets else -1)

    def levels_of(effect):
        extra = effects[effect]["AdditionalStatSets"] or []
        return [[level, g, row_of(effects[effect]["StatSet"], level), *[row_of(s, level) for s in extra]]
                for level, g in sorted(per_level.get(effect, []))]

    def by_actor_level(rows):
        """A set's stats between its rows' ActorLevels (StatInterpolations 2: a straight line)."""
        lines = {}
        if len(rows) > 1:
            for r in rows:
                # The interpolations are those of the FloatStats first, then of the AdditionalStats.
                hows = (r["StatInterpolations"] or [])[len(r["FloatStats"] or []):]
                for k, v, how in zip(r["AdditionalStats"] or [], r["AdditionalStatsValues"] or [], hows):
                    if how == 2:
                        lines.setdefault(stat_ids[k], []).append([int(r["ActorLevel"]), v])
        return {"lines": lines} if lines else {}

    def skill(effect):
        e = effects[effect]
        s = e["StatSet"]
        a = active[e["ActiveSkill"]]["Id"] if e["ActiveSkill"] is not None else ""
        constants, implicit = {}, []
        if s is not None:
            constants = {stat_ids[k]: v for k, v in zip(set_rows[s]["ConstantStats"] or [], set_rows[s]["ConstantStatsValues"] or [])}
            implicit = [stat_ids[k] for k in set_rows[s]["ImplicitStats"] or []]
        levels = levels_of(effect)
        first = gepl[levels[0][1]] if levels else None
        first_set = gesspl[levels[0][2]] if levels and levels[0][2] >= 0 else None
        out = {"effect": effect, "id": e["Id"], "active": a, "castMs": e["CastTime"], "levels": levels}
        # The skill's ActiveSkillTypes (its ActiveSkill's, with the effect's added and without its excluded ones): the
        # action's kind (vtable +0x10, 0x141988e30: Attack 0, Spell 1, else 2) and the type flag stats the projectile
        # count's calculators read (Poe2ProjectileCount).
        if e["ActiveSkill"] is not None:
            if ts := projectile_art.types_of(e, active, skill_types):
                out["types"] = ts
        if e["Animation"] is not None:
            out["animation"] = animations[e["Animation"]]
        if first and first["Cooldown"]:
            out["cooldownMs"] = first["Cooldown"]
        if group := cooldowns.group_of(first):
            out["cooldownGroup"] = group
        if first_set and first_set["BaseMultiplier"]:
            out["multiplier"] = first_set["BaseMultiplier"]
        if constants:
            out["stats"] = constants
        if implicit:
            out["flags"] = implicit
        # What the further stat sets of a minion's own skills add (the Brute's shockwave, the Sniper's gas cloud).
        if a == "boneshatter_minion" or "is_commandable_skill" in implicit:
            further = [{"id": set_rows[x]["Id"], "multiplier": gesspl[row_of(x, 1)]["BaseMultiplier"] or 0,
                        "stats": {stat_ids[k]: v for k, v in zip(set_rows[x]["ConstantStats"] or [], set_rows[x]["ConstantStatsValues"] or [])}}
                       for x in e["AdditionalStatSets"] or []]
            if further:
                out["further"] = further
        # Stats whose value goes by the user's level while the effect has one level row only (the Skeletal Cleric's heal):
        # [ActorLevel, value] per row of the stat set.
        rows = [gesspl[i] for _, i in sorted(stat_sets.get(s, {}).items())] if s is not None else []
        if len(rows) > len(levels) == 1:
            by_level = {}
            for r in rows:
                for k, v in zip(r["AdditionalStats"] or [], r["AdditionalStatsValues"] or []):
                    by_level.setdefault(stat_ids[k], []).append([int(r["ActorLevel"]), v])
            if by_level:
                out["byLevel"] = by_level
        if "is_commandable_skill" in implicit:
            if first and first["StoredUses"] > 1:
                out["storedUses"] = first["StoredUses"]
            if rows and rows[0]["SpellCritChance"]:
                out["critical"] = rows[0]["SpellCritChance"]
            out.update(by_actor_level(rows))
            more = []
            for x in e["AdditionalStatSets"] or []:
                own = [gesspl[i] for _, i in sorted(stat_sets.get(x, {}).items())]
                part = {"id": set_rows[x]["Id"],
                        "stats": {stat_ids[k]: v for k, v in zip(set_rows[x]["ConstantStats"] or [], set_rows[x]["ConstantStatsValues"] or [])},
                        "flags": [stat_ids[k] for k in set_rows[x]["ImplicitStats"] or []], **by_actor_level(own)}
                if own and (hit := spell_damage(dict(zip([stat_ids[k] for k in own[0]["FloatStats"] or []],
                                                         own[0]["FloatStatsValues"] or [])), set_rows[x])) is not None:
                    part["spell"] = hit
                more.append(part)
            if more:
                out["more"] = more
        if e["MinionType"] is not None:
            out["minion"] = True
        out.update(record_variations(e))
        if a.startswith("monster_projectile"):
            kind = "spell" if a == "monster_projectile_spell" else "attack"
            # The row's Id: 0.5.5's stat sets have it as a constant, 1.0's only as the effect's SkillID (all 725 resolve).
            p = variations[kind].get(constants.get("monster_projectile_variation", e["SkillID"]))
            if p is not None:
                out["projectile"] = {"id": projectiles[p]["Id"], "speed": projectiles[p]["ProjectileSpeed"],
                                     "radius": projectiles[p]["CollisionRadius"],
                                     "useTarget": bool(projectiles[p]["UseTargetLocation"])}
                if kind == "attack":
                    out["projectile"]["hand"] = of_hand[constants.get("monster_projectile_variation", e["SkillID"])]
        if a in MORTARS:
            # The shell: the MonsterMortar row whose Id is the skill's skill_behaviour_variation (stat 0x1733: the skill stat
            # builder writes GrantedEffects +0x9b, schema SkillID, at 0x141e9699f; the MonsterMortar action reads it in
            # its resource list 0x141538b40 and its row lookup 0x141beb1b0, "MonsterMortar Variation not recognized").
            variation = constants.get("skill_behaviour_variation", e["SkillID"])
            p = mortars.get(variation)
            if p is not None:
                out["projectile"] = {"id": projectiles[p]["Id"], "speed": projectiles[p]["ProjectileSpeed"],
                                     "radius": projectiles[p]["CollisionRadius"], "mortar": variation,
                                     "useTarget": bool(projectiles[p]["UseTargetLocation"]),
                                     # MonsterMortar row byte +0x38 (schema _5): the volley is one shell (the
                                     # action's vtable +0x918, 0x141beae10).
                                     "single": bool(mortar_rows[variation]["_5"])}
        if a == "monster_soulrend" and (shot := art_projectile(e, constants)) is not None:
            out["projectile"] = shot
        if a == "melee" and "skill_can_fire_arrows" in implicit and (shot := art_projectile(e, constants)) is not None:
            out["arrow"] = shot
        floats = {}
        if first_set and s is not None:
            floats = dict(zip([stat_ids[k] for k in first_set["FloatStats"] or []], first_set["FloatStatsValues"] or []))
            # A commanded skill's damage has other names (Ice Armour's "added", Shattering Roar's "secondary").
            if "is_commandable_skill" in implicit:
                floats = {re.sub(r"^(?:spell|secondary)_(minimum|maximum)_(?:base|added)_", r"spell_\1_base_", k): v for k, v in floats.items()}
            damaging = s
            # A Husk's cloud: its damage is the detonation's, in the further set.
            if "triggered_poison_cloud_on_minion_death" in implicit and e["AdditionalStatSets"]:
                damaging = e["AdditionalStatSets"][0]
                blast = gesspl[row_of(damaging, 1)]
                floats = dict(zip([stat_ids[k] for k in blast["FloatStats"] or []], blast["FloatStatsValues"] or []))
            if (spell := spell_damage(floats, set_rows[damaging])) is not None:
                out["spell"] = spell
            over_time = {t: round(floats[f"base_{t}_damage_to_deal_per_minute"], 4) for t in TYPES
                         if floats.get(f"base_{t}_damage_to_deal_per_minute", 0) > 0}
            if over_time:
                out["dot"] = {"be": round(set_rows[s]["BaseEffectiveness"], 4),
                              "inc": round(set_rows[s]["DamageIncrementalEffectiveness"], 5), "perMinute": over_time, **growth(set_rows[s])}
        # The Undertaker has only cold damage over time. Retain its own art and
        # use the base Soulrend projectile for the server flight approximation.
        if (a == "monster_soulrend" and soulrend and floats.get("base_cold_damage_to_deal_per_minute", 0) > 0
                and e["Id"] in ("CoffinWretchBabySoulrend1", "CoffinWretchBabySoulrend2")):
            out["coldSoulrend"] = {"be": set_rows[s]["BaseEffectiveness"],
                                   "inc": set_rows[s]["DamageIncrementalEffectiveness"],
                                   "perMinute": floats["base_cold_damage_to_deal_per_minute"],
                                   "speed": soulrend["ProjectileSpeed"], "radius": soulrend["CollisionRadius"], **growth(set_rows[s])}
        if shares := hit_shares(floats, constants):
            out["hitTypes"] = shares
        if constants.get("alternate_minion") in summoned:
            out["summon"] = {"variety": summoned[constants["alternate_minion"]],
                             "count": max(1, constants.get("number_of_monsters_to_summon", 1))}
        if a == "delayed_blast" and (r := released_effect(e["_22"], misc_by_hash)) is not None:
            out["released"] = r
        # The server-spawned objects (PORTING-POE2.md, "Spawned objects of the regular monsters"): a GeometryTrigger's
        # row, a SpawnObject's row and types, a TriggerBeam's row, as bosses.py writes the bosses' (spawned_objects.py).
        if a == "geometry_trigger" and (t := spawned_objects.geometry_trigger(e["SkillID"])) is not None:
            out["trigger"] = t
        if a == "spawn_object" and (so := spawned_objects.spawn_object(e["SkillID"])) is not None:
            out["spawn"] = so
        if a == "trigger_beam" and (tb := spawned_objects.trigger_beam(e["SkillID"])) is not None:
            out["beam"] = tb
        # The shape the client's Geometry action collects its targets in (geometry_attacks.py): the server's hit test.
        if a in geometry_attacks.KINDS and (g := geometry_attacks.geometry_attack(e["SkillID"])) is not None:
            out["geometry"] = g
        if re.search(r"OnDeath|DeathExplode", e["Id"]):
            out["role"] = "death"
        elif "animation" not in out and a not in SELF_STARTED:
            out["role"] = "part"
        else:
            out["role"] = "move"
        return out

    class_default = animation_clips.class_defaults(dat.table("Animation"), effects)

    rows = []
    for vid in base:
        if vid in bosses or vid not in by_id:
            continue
        r = by_id[vid]
        variety_tags = {tags[k] for k in r["Tags"] or []}
        skills = [skill(e) for e in r["GrantedEffects"] or []]
        if not any(s["role"] == "move" and not s.get("cooldownMs") for s in skills):
            for s in skills:
                if s["role"] == "part" and not s.get("cooldownMs") and "projectile" in s and (key := class_default(s["effect"])) \
                        and any(key in animation_clips.act_keys(act, stance=r.get("Stance") or None) for act in r["ACTFiles"] or []):
                    s["role"], s["animation"] = "move", key
        moves = [s for s in skills if s["role"] == "move"]
        parts = [s for s in skills if s["role"] == "part"]
        # Each part goes to the move sharing the most words with it (none: unattached, unused).
        for p in parts:
            best = max(moves, key=lambda m: len(words(m["id"]) & words(p["id"])), default=None)
            if best is not None and words(best["id"]) & words(p["id"]):
                best.setdefault("parts", []).append(p["id"])
            elif "monster_has_on_death_mechanic" in variety_tags:
                p["role"] = "death"     # the Blood Carrier's burst and ground: no move fires them
        chain = ot_chain(roots[vid])
        text = "\n".join(chain)
        entry = {"id": vid, "name": r["Name"]}
        if re.search(r"Pathfinding\s*\{[^}]*\bimmobile\s*=\s*true", text):
            entry["immobile"] = True
            m = re.search(r"(?:create|on)_state_(\w+?)_(\d+)\s*=\s*\{[^}]*SetImmobile\(\s*false\s*\)", text)
            if m:
                entry["mobileState"] = {"state": m.group(1), "value": int(m.group(2))}
        t = sorted(variety_tags & AI_TAGS)
        if t:
            entry["tags"] = t
        entry["skills"] = skills
        rows.append(entry)
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as f:
        f.write("{\"monsters\": [\n" + ",\n".join(" " + json.dumps(m, separators=(",", ":"), ensure_ascii=False) for m in rows) + "\n]}\n")
    print(f"{len(rows)} monsters, {sum(len(m['skills']) for m in rows)} skills, "
          f"{sum(1 for m in rows if m.get('immobile'))} immobile -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    dat.refuse_arguments(__doc__)
    main()
