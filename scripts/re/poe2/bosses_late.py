"""Writes data/poe2/bosses-late.json: the PoE2 bosses from Act 4 on (PORTING-POE2.md, wave 78), from the game data.

    python scripts/re/poe2/bosses_late.py ["C:/.../Path of Exile 2/Bundles2"]

Scope (WorldAreas, Bosses_MonsterVarietiesKeys): Act 4 rows (kind "act4"), Act 5 rows ("act5"), Act 6 rows
("interlude": the three interludes until 0.5, the dreams and the Beast in 1.0), the trials Sanctum_1..4 (Trial of the Sekhemas) and G3_10 (Trial of Chaos) ("trial"), and every
IsMapArea row with bosses: the pinnacle and league arenas ("pinnacle", PINNACLE below) and the maps ("map").
Also: B0's act 3 extras (Design, Programming_Lite: "other"), Tavakai's second and third stages, and every
BossHealthBar variety in no area's Bosses column ("standalone": the STANDALONE / CRUEL / league copies; no areas).
Left out: [DNT] varieties (the Dog Trader placeholder of four maps) and the test areas (BossRush_*).

Per boss variety:
- the MonsterVarieties numbers (percent of DefaultMonsterStats at the level: life, damage, experience; attack time
  ms, distances, size, speed, poise, crit), BossHealthBar, the quest flag of the kill, Special_Mods / Endgame_Mods
  with their stats (MonsterUniqueT2Boss: item rarity +1600 %, i_am_boss_of_tier 2; MonsterMapBossT1..3, ...);
- from its .ot (the base type's own file): the StateMachine's shared states (the fight's phases and arena switches)
  and set_monster_delay_item_drops_millis (the drop delay after the death);
- every GrantedEffects entry ("skills"): its ActiveSkills id (the kind of move), Animation key, the clip its .act
  gives that key (LATER_STANCES: in the stance the skill is used in), the clip's length and its first gameplay event (contact / target / slam ...: the telegraph, ms); "clips": the key's clip
  outside the stances and in each stance with one of its own, with all its named events (the times of a move's parts) and
  where on the boss they are ("at"),
  GrantedEffectsPerLevel's cooldown and stored uses, the stat sets' BaseEffectiveness and
  DamageIncrementalEffectiveness ("growth": the IncrementalEffectiveness where it is not the usual one), their float damage stats (spell_minimum/maximum_base_<type>_damage,
  base_<type>_damage_to_deal_per_minute) and the shape stats (radius, duration, action distance, projectiles,
  conversion, more damage), GESSPL's BaseMultiplier (more damage, 1/10000) and the varieties its minion stats name
  through SummonedSpecificMonsters (the adds);
- its lines: NPCTextAudio rows whose NPCs entry is the variety (NPCs.Metadata = the variety Id), grouped by move (the
  Id without its trailing <n> / Random: XeshtBoss_HandSlam, GoblinGiantBossSlam).

The .ais AI files are not in the bundles: when a boss uses which move, its phase thresholds and its add waves are
the server's and not here.
"""
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
if len(sys.argv) > 1:
    os.environ["POE2_BUNDLES"] = sys.argv[1]
sys.path.insert(0, HERE)
import cooldowns  # noqa: E402
import dat  # noqa: E402
from spell_growth import growth  # noqa: E402
sys.argv = sys.argv[:1] + ([os.environ["POE2_BUNDLES"]] if "POE2_BUNDLES" in os.environ else [])
import animation_clips  # noqa: E402  (act_keys)
import monster_varieties as mvs  # noqa: E402  (fetch, read_text, act_clips, clip_events)

OUT = os.path.join(REPO, "data", "poe2", "bosses-late.json")
PINNACLE = re.compile(r"^(MapUberBoss_|BreachDomain_|ChayulaLeague_TowerBoss|RitualLeagueBoss|ExpeditionSubArea_|"
                      r"ExpeditionLeagueBoss|Abyss_|Delirium_|MapMothersoul_)")
TRIALS = {"Sanctum_1", "Sanctum_2", "Sanctum_3", "Sanctum_4", "G3_10"}
# B0's inventory (bosses/B0-bosses.md) gives B3 these act 3 rows too: the Ritual design area and the Incursion test.
OTHER = {"Design", "Programming_Lite"}
# The varieties a fight hands over to (B0's EXTRA_VARIETIES): Tavakai's second and third stages, the Beast's last.
EXTRA_VARIETIES = {"Metadata/Monsters/KaruiChieftain/KaruiCaptainBoss_2": ("G4_11_2", "act4"),
                   "Metadata/Monsters/KaruiChieftain/KaruiCaptainBoss_3": ("G4_11_2", "act4"),
                   "Metadata/Monsters/TheBeast/Phase3/TheBeastPhase3": ("G6_6_2", "interlude")}
# Skills a boss uses in a later stance of its .act only, where their key has another clip (BossAttack1: Lumerius's
# banner_slam_01, and phase2_dash_attack_01 in stance3). By the skill's id: the client names no such link.
LATER_STANCES = [(re.compile("LumeriusBossP2"), "stance3"),
                 (re.compile("MidwifeBossDualWield|MidwifeSummonBabies2"), "stance3")]
SHAPE = ["active_skill_area_of_effect_radius_+%_final", "base_skill_effect_duration", "spell_maximum_action_distance_+%",
         "attack_maximum_action_distance_+", "number_of_additional_projectiles", "projectile_spread_radius",
         "monster_projectile_variation", "monster_dodge_direction", "monster_dodge_distance",
         "active_skill_damage_+%_final", "active_skill_base_physical_damage_%_to_convert_to_chaos",
         "active_skill_base_physical_damage_%_to_convert_to_fire", "active_skill_base_physical_damage_%_to_convert_to_cold",
         "active_skill_base_physical_damage_%_to_convert_to_lightning", "active_skill_base_area_of_effect_radius",
         "ground_caustic_art_variation"]
# Ids of rows, which no sum makes sense of.
VARIATIONS = {"monster_projectile_variation", "ground_caustic_art_variation", "monster_dodge_direction"}
TYPES = ["physical", "fire", "cold", "lightning", "chaos"]
GAMEPLAY_EVENTS = ["contact", "slam", "target", "fire", "projectile", "impact", "cast", "explode", "release"]


def kind_of(area):
    if area["Id"] in TRIALS:
        return "trial"
    if area["Id"] in OTHER:
        return "other"
    if PINNACLE.match(area["Id"]):
        return "pinnacle"
    if area["IsMapArea"]:
        return "map"
    if area["Act"] == 4:
        return "act4"
    if area["Act"] == 5:
        return "act5"
    if area["Act"] == 6:
        return "interlude"
    return None


def clips_of(variety, key, effect):
    """The clips the .act gives a skill's animation key, in the stance the skill is used in."""
    stance = next((s for pattern, s in LATER_STANCES if pattern.search(effect)), None)
    if stance is None:
        return mvs.act_clips(variety, key)
    return [e["clip"] for act in variety["ACTFiles"] or [] for e in keys_in(act, stance).get(key, {}).get("pool", [])]


def clip_timing(variety, key, effect):
    """(clip, length ms, first gameplay event ms) of the clip the .act gives the skill's animation key, or Nones."""
    if not key:
        return None, None, None
    clips = clips_of(variety, key, effect)
    if not clips:
        return None, None, None
    clip = clips[0]
    for ao in variety["AOFiles"] or []:
        for path in [ao]:
            mvs.fetch([path])
            text = mvs.read_text(path)
            if not text or not (m := mvs.ANIMATIONS.search(text)):
                continue
            try:
                entries = json.loads(m.group(1))
            except ValueError:
                continue
            for c in entries:
                if c.get("name") != clip:
                    continue
                events = c.get("events") or []
                length = max([e.get("end_time", e.get("time", 0)) for e in events] or [0])
                hit = next((e["time"] for name in GAMEPLAY_EVENTS for e in events
                            if e.get("type") == "StandardEventType" and e.get("name") == name and "time" in e), None)
                return clip, round(length * 1000) or None, None if hit is None else round(hit * 1000)
    return clip, None, None


def stances_of(variety):
    """The stance names of the variety's .act files and their parents, in the files' order."""
    names, todo, seen = [], list(variety["ACTFiles"] or []), set()
    while todo:
        path = todo.pop(0)
        if not path or path in seen:
            continue
        seen.add(path)
        animation_clips.fetch([path])
        text = animation_clips.read_text(path) or ""
        toks = animation_clips.tokens(text)
        names += [toks[i + 1] for i, t in enumerate(toks[:-1]) if t == "stance" and toks[i + 1] not in names]
        todo += re.findall(r'^\s*parent\s+"([^"]+)"', text, re.M)
    return names


_rigs = {}


def rig_clips(ao):
    """animation_clips.rig's clips of an .ao, each with "at": {event: [[x, y] or None, ...]}, where its named events are (model
    space, world units; in the order of their times), for the events with a place."""
    if ao not in _rigs:
        clips = animation_clips.rig(ao)[0] or {}
        seen = set()
        for _, text in animation_clips.ao_chain(ao):
            for c in animation_clips.json_list(animation_clips.block(text, "AnimationController")) or []:
                if not isinstance(c, dict) or c.get("name") not in clips or c["name"] in seen:
                    continue
                seen.add(c["name"])
                at = {}
                for e in sorted((e for e in c.get("events") or [] if isinstance(e, dict) and isinstance(e.get("time"), (int, float))),
                                key=lambda e: e["time"]):
                    if e.get("type") == "StandardEventType" and e.get("name"):
                        place = e.get("position")
                        at.setdefault(e["name"], []).append([round(float(v), 1) for v in place[:2]] if isinstance(place, list) and len(place) == 3 else None)
                # (An event the rig has too, from the .amd, would shift the order: then no place is told.)
                clips[c["name"]]["at"] = {n: v for n, v in at.items() if any(v) and len(v) == len(clips[c["name"]].get("events", {}).get(n, []))}
        _rigs[ao] = clips
    return _rigs[ao]


def prefetch(aos, acts):
    """Fetches the .ao and .act files with their parents and rigs in a few runs of the extractor, a generation at a time."""
    todo, seen = set(aos) | set(acts), set()
    while todo:
        animation_clips.fetch(todo)
        seen |= todo
        found = set()
        for p in todo:
            text = animation_clips.read_text(p) or ""
            if p.endswith(".act"):
                found.update(re.findall(r'^\s*parent\s+"([^"]+)"', text, re.M))
            elif p.endswith(".ao"):
                found.update(e if e.endswith(".ao") else e + ".ao" for e in animation_clips.extends_of(text))
                if (m := re.search(r'\bmetadata\s*=\s*"([^"]+)"', animation_clips.block(text, "AnimationController") or "")):
                    found.add(m.group(1))
        todo = found - seen


_keys = {}


def keys_in(act, stance):
    if (act, stance) not in _keys:
        _keys[act, stance] = animation_clips.act_keys(act, stance=stance)
    return _keys[act, stance]


_stances = {}


def stance_clips(variety, key):
    """Each clip the .act gives the key, outside the stances (no "stance") and in those that have another one: its length
    and its named events (ms), as the client's rig has them. The camera's, the sound's and the turning's (bb_) are left out.
    Which of a pool's clips the client plays is its choice: the first is taken, "pool" says how many there are."""
    out = []
    acts = tuple(variety["ACTFiles"] or [])
    if acts not in _stances:
        _stances[acts] = stances_of(variety)
    for stance in [None, *_stances[acts]]:
        clips = [e["clip"] for act in variety["ACTFiles"] or []
                 for e in keys_in(act, stance).get(key, {}).get("pool", [])]
        if not clips or any(c["clip"] == clips[0] for c in out):
            continue
        found = next((r[clips[0]] for ao in variety["AOFiles"] or [] if clips[0] in (r := rig_clips(ao))), None)
        entry = {**({"stance": stance} if stance else {}), "clip": clips[0], **({"pool": len(clips)} if len(clips) > 1 else {})}
        if found:
            entry["ms"] = found["length"]
            events = {n: t for n, t in found.get("events", {}).items() if n != "audio" and not n.startswith("bb_")}
            if events: entry["events"] = events
            if (at := {n: v for n, v in found.get("at", {}).items() if n in events}): entry["at"] = at
        out.append(entry)
    return out


def ot_facts(roots):
    """(shared states, drop delay ms) from the own .ot files of the variety's types (dat.ot_roots), without their parents."""
    paths = [r + ".ot" for r in roots]
    mvs.fetch(paths)
    text = "\n".join(mvs.read_text(p) or "" for p in paths)
    states = []
    if (m := re.search(r'define_shared_state\s*=\s*"([^"]*)"', text)):
        states = [s.strip() for s in m.group(1).split(";") if s.strip()]
    delay = re.findall(r"set_monster_delay_item_drops_millis\s*=\s*(\d+)", text)      # the last file's is in force
    return states, int(delay[-1]) if delay else None


def main():
    wa = dat.table("WorldAreas"); mv = dat.table("MonsterVarieties"); ge = dat.table("GrantedEffects")
    gepl = dat.table("GrantedEffectsPerLevel"); gess = dat.table("GrantedEffectStatSets")
    gesspl = dat.table("GrantedEffectStatSetsPerLevel"); acts = dat.table("ActiveSkills"); stats = dat.table("Stats")
    mods = dat.table("Mods"); anim = dat.table("Animation"); qf = dat.table("QuestFlags"); nta = dat.table("NPCTextAudio")
    npcs = dat.table("NPCs"); ssm = dat.table("SummonedSpecificMonsters"); mtypes = dat.table("MonsterTypes")
    resist = dat.table("MonsterResistances")
    # SummonedSpecificMonsters Id -> the summoned variety (the skills' minion stats hold the Id).
    summoned = {r["Id"]: mv[r["MonsterVarietiesKey"]]["Id"] for r in ssm if r["MonsterVarietiesKey"] is not None}
    sid =lambda i: stats[i]["Id"] if i is not None else None
    per_level = {}
    for r in gepl:
        per_level.setdefault(r["GrantedEffect"], []).append(r)
    set_levels = {}
    for r in gesspl:
        set_levels.setdefault(r["StatSet"], []).append(r)

    lines_of = {}
    for r in nta:
        for n in r["NPCs"] or []:
            if n is not None and npcs[n]["Metadata"]:
                lines_of.setdefault(npcs[n]["Metadata"], []).append(r)

    def mod(i):
        m = mods[i]
        return {"id": m["Id"], "stats": {sid(m[f"Stat{k}"]): m[f"Stat{k}Value"][0] for k in range(1, 9)
                                         if m[f"Stat{k}"] is not None}}

    def skill(i, variety):
        g = ge[i]
        a = acts[g["ActiveSkill"]]["Id"] if g["ActiveSkill"] is not None else None
        key = anim[g["Animation"]]["Id"] if g["Animation"] is not None else None
        levels = sorted(per_level.get(i, []), key=lambda r: r["Level"])
        first = levels[0] if levels else None
        clip, length, hit = clip_timing(variety, key, g["Id"])
        out = {"effect": g["Id"], "row": i, "skill": a, "animation": key, "clip": clip, "clipMs": length, "hitMs": hit,
               "cooldownMs": first["Cooldown"] if first else 0, "uses": first["StoredUses"] if first else 0,
               **({"cooldownGroup": group} if (group := cooldowns.group_of(first)) else {}),
               **({"clips": in_stances} if key and (in_stances := stance_clips(variety, key)) else {}),
               "sets": []}
        main_shape, main_share = {}, 0
        for s in [g["StatSet"]] + (g["AdditionalStatSets"] or []):
            if s is None:
                continue
            st = gess[s]
            const = dict(zip(map(sid, st["ConstantStats"] or []), st["ConstantStatsValues"] or []))
            rows = sorted(set_levels.get(s, []), key=lambda r: r["GemLevel"])
            floats = dict(zip(map(sid, rows[0]["FloatStats"] or []), rows[0]["FloatStatsValues"] or [])) if rows else {}
            added = dict(zip(map(sid, rows[0]["AdditionalStats"] or []), rows[0]["AdditionalStatsValues"] or [])) if rows else {}
            entry = {"id": st["Id"], "baseEffectiveness": round(st["BaseEffectiveness"], 4),
                     "incrementalEffectiveness": round(st["DamageIncrementalEffectiveness"], 5), **growth(st)}
            # A stat set may give only one end (the other then equals it).
            hitd = {}
            for t in TYPES:
                lo, hi = floats.get(f"spell_minimum_base_{t}_damage"), floats.get(f"spell_maximum_base_{t}_damage")
                if lo is not None or hi is not None:
                    hitd[t] = [round(lo if lo is not None else hi, 4), round(hi if hi is not None else lo, 4)]
            dot = {t: round(floats[f"base_{t}_damage_to_deal_per_minute"], 4) for t in TYPES
                   if f"base_{t}_damage_to_deal_per_minute" in floats}
            shape = {k: v for k, v in {**const, **added}.items() if k in SHAPE}
            share = rows[0]["BaseMultiplier"] if rows else 0
            if not out["sets"]:
                main_shape, main_share = shape, share
            else:
                # As the client composes a further set (0x1422d3770): on top of the main one's stats, less the ignored ones;
                # the share of the damage is its own by UseSetAttackMulti, else the main one's.
                ignored = {sid(k) for k in st["IgnoredStats"] or []}
                kept = {k: v for k, v in main_shape.items() if k not in ignored}
                shape = {k: kept.get(k, 0) + shape.get(k, 0) if k not in VARIATIONS else shape.get(k, kept.get(k))
                         for k in {**kept, **shape}}
                share = share if share or st["UseSetAttackMulti"] else main_share
            if share:
                entry["moreDamagePermyriad"] = share
            summons = sorted({summoned[v] for k, v in {**const, **added}.items()
                              if ("minion" in (k or "") or "summon" in (k or "")) and v in summoned})
            if summons: entry["summons"] = summons
            if hitd: entry["hit"] = hitd
            if dot: entry["dotPerMinute"] = dot
            if shape: entry["shape"] = shape
            out["sets"].append(entry)
        return out

    # Placements: (variety row, area or None, kind) for every boss of the scope.
    area_by_id = {a["Id"]: a for a in wa}
    placements = []
    for area in wa:
        kind = kind_of(area)
        if kind is None or area["Id"].startswith("BossRush_"):
            continue
        placements += [(b, area, kind) for b in area["Bosses_MonsterVarietiesKeys"] or [] if b is not None]
    row_of = {v["Id"]: v["_row"] for v in mv}
    for vid, (area_id, kind) in EXTRA_VARIETIES.items():
        if vid in row_of and area_id in area_by_id:
            placements.append((row_of[vid], area_by_id[area_id], kind))
    placed = {b for b, _, _ in placements} | {b for a in wa for b in a["Bosses_MonsterVarietiesKeys"] or [] if b is not None}
    placements += [(v["_row"], None, "standalone") for v in mv if v["BossHealthBar"] and v["_row"] not in placed]
    placements = [(b, a, k) for b, a, k in placements if not (mv[b]["Name"] or "").startswith("[DNT")]

    # One steamdump run for every file the bosses need (a run per file takes seconds).
    roots = dat.ot_roots([mv[b] for b in sorted({b for b, _, _ in placements})])
    paths = set()
    for b in {b for b, _, _ in placements}:
        v = mv[b]
        paths.update(v["ACTFiles"] or []); paths.update(v["AOFiles"] or [])
        paths.update(t + ".ot" for t in roots[v["Id"]])
    paths = sorted(p for p in paths if p)
    for i in range(0, len(paths), 200):
        mvs.fetch(paths[i:i + 200])
    prefetch([p for p in paths if p.endswith(".ao")], [p for p in paths if p.endswith(".act")])

    bosses = {}
    for b, area, kind in placements:
        v = mv[b]
        where = [{"area": area["Id"], "name": area["Name"], "level": area["AreaLevel"], "kind": kind}] if area else []
        if v["Id"] in bosses:
            bosses[v["Id"]]["areas"] += where
            continue
        states, delay = ot_facts(roots[v["Id"]])
        lines = {}
        for r in lines_of.get(v["Id"], []):
            move = re.sub(r"_?(\d+|Random)$", "", r["Id"]) or r["Id"]
            lines.setdefault(move, []).append({"id": r["Id"], "text": r["Text"]})
        bosses[v["Id"]] = {
            "id": v["Id"], "row": b, "name": v["Name"], "areas": where,
            "lifeMultiplier": v["LifeMultiplier"], "damageMultiplier": v["DamageMultiplier"],
            "experienceMultiplier": v["ExperienceMultiplier"], "attackMs": v["AttackSpeed"],
            "attackDistance": [v["MinimumAttackDistance"], v["MaximumAttackDistance"]], "size": v["ObjectSize"],
            "speed": v["MovementSpeed"], "poise": v["PoiseThreshold"], "crit": round(v["AttackCrit"], 4),
            "bossBar": v["BossHealthBar"],
            "damageSpread": mtypes[v["MonsterType"]]["DamageSpread"] if v["MonsterType"] is not None else 20,
            "resistances": [resist[r]["Id"] for r in (mtypes[v["MonsterType"]]["MonsterResistances"] or [])
                            if r is not None] if v["MonsterType"] is not None else [],
            "questFlag": qf[v["Questflag"]]["Id"] if v["Questflag"] is not None else None,
            "mods": [mod(m) for m in (v["Special_Mods"] or []) + (v["Endgame_Mods"] or []) if m is not None],
            "sharedStates": states, "dropDelayMs": delay,
            "skills": [skill(g, v) for g in v["GrantedEffects"] or [] if g is not None],
            "lines": [{"move": k, "lines": vs} for k, vs in lines.items()]}
    out = sorted(bosses.values(), key=lambda x: (min([a["level"] for a in x["areas"]] or [999]), x["id"]))
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        json.dump(out, f, ensure_ascii=False, indent=1)
    kinds = {}
    for x in out:
        for k in [a["kind"] for a in x["areas"]] or ["standalone"]:
            kinds[k] = kinds.get(k, 0) + 1
    print(f"{len(out)} bosses, {sum(len(x['skills']) for x in out)} skills, "
          f"{sum(len(l['lines']) for x in out for l in x['lines'])} lines, placements {kinds} -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    main()
