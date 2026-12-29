"""Writes data/poe2/animation-clips.json: the animation clips the client plays for the server's monsters, with what the
server needs to land their hits when the client's animations do (PORTING-POE2.md, "Hit timing from animation data").

    python scripts/re/poe2/animation_clips.py ["<install>/Bundles2"]      (or set POE2_BUNDLES)

Inputs: data/poe2/monster-varieties*.json (monster_varieties.py, variety_files.py), the Steam bundles
through steamdump (cached in Tools/re/out/poe2, as dat.py and monster_varieties.py do).

For every variety:
- its MonsterVarieties AOFiles (the client builds the object with one of them) and ACTFiles;
- slow_animations_go_to_idle: the .ot chain's `Actor { slow_animations_go_to_idle = ... }` (Actor resource +0x102,
  field registration 0x141e4ab50), first value child-first;
- action_attack_or_cast_time_uses_animation_length: the .ot chain's Stats (Monster.ot sets it to 1; a few set it back to 0,
  written `set_action_...`: Count Geonor, Tavakai, the Raven Trickster);
- "stance": MonsterVarieties `Stance`, when set: the ACT stance the client creates the monster in (the Mud Burrow's
  ranged Flesh Larva: "stance2", the only stance its SpellProjectile, static_spell_projectile_01, exists in);
- "asks": the key the client asks for each GrantedEffects entry that names no Animation and is not in "skills", by its
  action class (asked_keys): what decides whether the client can play the entry as an action of its own;
- "stances": for every `stance` block of the ACT and its parents, the keys it adds to the top-level ones (an actor in that
  stance finds them, one in another stance does not); absent without one that adds any;
- "stanceNumber": that stance's place among its ACT's stances (0: the top level), as the creation data names it;
- "stanceActs": for every other stance than the one of "acts", the keys it plays otherwise, as "acts" has them (null: it has none):
  what a ChangeToStanceN changes (the Crowbell's stance3 plays bell_combo_01 for the Flurry that is attack_combo_01 before).
  "stance1" is the top level once a creation stance is left. The clips of all of them are in "rigs";
- "acts": the ACT's top-level keys, with the keys of the variety's stance block over them (other stance blocks are
  skipped), as pools of entries {"clip", options...}. The options are the
  ACT modifiers the client's ACT parser 0x142934d90 reads: weight, speed, attack_time, min_speed, max_speed,
  min_duration, max_duration, max_slow_time, variation. A key written as `A then B` keeps its parts in "then"; `@Key` is
  resolved to that key's pool; a parent ACT's keys are inherited.

For every .ao a variety uses ("rigs"): its rig (.amd: the AnimationController metadata of the .ao chain) and, for each clip
an ACT pool names, its length (ms) and:
- "events": every named event in ms, the .amd's (unless an .ao sets exclude_metadata_events) and the .ao chain's
  AnimationController StandardEventType events (child first: a child's clip replaces its parent's);
- "contactAt": the "position" (x, y: model space, world units) of each "contact" of "events", in the same order; null for
  one without a position or from the .amd; absent when none has one. It is where a geometry skill of origin 3 is centred
  (Poe2GeometryAttack.ContactCell);
- "contactUp": how high above the ground (world units: the position's z, which counts down) each of "contactAt" is; absent when all are 0.
  A triggered projectile has to be told it (S->C 0x1f9), or the client starts it 138 units up;
- "at": the "position" of the other named events in the same way, {name: [place, ...]}, for each that has one (not of "footstep"), with its
  "contact_ref" behind it as [x, y, x2, y2] when it has that: where a triggered part of origin 3 is centred (the Crowbell's bell_attack_01:
  "geotrigger" 256 units ahead);
- "contactRef": the "contact_ref" of the same events in the same way (the event's +0x54: point 10 of a geometry skill, client
  0x14207fc30; null for one without, or all zero, which the client takes for none);
- "trail": the MeleeTrailEventType [time, end_time] in ms (the visual swing trail);
- "moves": the clip's MoveEventType events, by which the client moves the object itself while an action plays the clip
  (PORTING-POE2.md, "A clip that moves its actor"). The event's data is `a b c mode d e direction scale` (parser 0x1420806d0):
  "turns" a turn of the facing aims the rest again (b), "toTarget" stops at the action's target (c), "dash" goes by the
  action's own step (d), "mode" Everything | Terrain | Nothing | LeapOver | ObjectsOnly, "push" (e). "path": [[ms, units
  ahead since the start], ...], from the event's position, else from the clip's root motion (0x142333a70) times scale;
  "side": units to the side (+x), only with a position that has one;
- "glides": the clip's PathfindActionComponentType events, by which the client carries the object along itself (glide_of);
- "slow": [slow_begin, slow_end] ms when the clip has both (SlowAnimationHandler 0x141b8d600 finds them);
- "patterns": the .ao chain's Melee section damage patterns of the clip (parser 0x141d47f60), as the client stores them:
  shape (Cone, Rectangle, Circle, Hourglass, Crescent), direction (Forward, Left, Right), rotation and angle (radians),
  length, width, x_axis_scale, offset, local_offset (world units), key_frames [[clip fraction, sweep progress], ...],
  increment_damage_stage ("stage"), damage_statset_index ("set": the stat set the strike deals its damage by),
  previous_patterns_to_exclude_from ("excludes": how many patterns before it keep whom they struck from it),
  push_targets ("push": [pushiness_modifier, push_distance_limit]: it takes those it struck along, 1.0.1 0x141d6a337),
  "stays" (move_with_initiator false, is_detached): its sweep does not go with an actor that the clip moves.

"strikeShares": for each effect of a variety with further stat sets (GrantedEffects Id): "effect" (its row) and "shares",
what a strike of each set deals (1/10000 of the hit; the main set first, then AdditionalStatSets in order), as
"damage_statset_index" counts them (client 0x141d540e0). null where the share is open: the main set and a further one both
have a BaseMultiplier and the further one has no UseSetAttackMulti. The client's builder of the sets' stats (0x1421cb160)
then reads as main + own, which gives some skills less than nothing (Earthrend's readied slam -40 %), so it is not used.
"animations": Animation.dat by Id: [row, the row's second bool] (the Actor's slow clamp skips categories with it set:
0x141e6642f reads the row's +9).
"fallbacks": Animation.dat by Id: the key the client plays instead when the variety's ACT lacks it (the row's +0xa;
the ACT lookup 0x141e63680 follows it recursively: MeleeCombo and MeleeFire -> Melee, OffFrenzy -> Frenzy,
SpellAreaOfEffectFire -> SpellProjectileFire -> SpellProjectile -> SpellAreaOfEffect).
"emergeMs" (per variety): its .ot declares the basic action Emerge and its ACT has a clip for it; how long that lasts.
"actMovementSpeed" (per variety): the ACT's `movement_speed` in the variety's stance (world units per second), for the
walk-speed audit.

Views: an .ao's AnimationController names clips cut from another (`view_of = "run_01" view_name = "x" view_begin = 220
view_end = 999`, ms; or the JSON "view": {"of", "begin", "end"}, seconds); both are read.

"root" of a clip: its rig's root motion (units ahead, evenly spaced over it; not of a view); "turns": how it turns the object
meanwhile ("kind", "data": rig); "aims": [from ms, to ms, degrees a second (0: at once), change], when it takes the action's
aim along to the target as it turns (recorded on build 27491293; "90 0 0" left it); "faces": [from ms, to ms, left, range, right],
when a "face" event, or a target update whose second and third words are 0, turns the object alone (left and right in degrees a second, 0 at once, right -1 as left; range in cells, 0 any;
the official server's 0x1fa, 28 Dec, 1.0.1: 27 of one clip within 3 degrees of it, up to 71 off without); "tableCharges": how the table_charge skills run (table_charges).
A clip the data cannot resolve is listed in "gaps" with the reason; nothing is guessed.
"""
import json
import os
import re
import struct
import sys
from pathlib import Path

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.dirname(HERE))
import dat  # noqa: E402
import variety_files  # noqa: E402
from install_data import steam_build  # noqa: E402

BUNDLES = sys.argv[1] if len(sys.argv) > 1 else dat.BUNDLES
dat.BUNDLES = BUNDLES
CACHE = dat.CACHE
OUT = os.environ.get("POE2_CLIPS_OUT", os.path.join(REPO, "data", "poe2", "animation-clips.json"))
BUILD = steam_build(Path(dat.BUNDLES))


def cached(path):
    return dat.cached(path)


def fetch(paths):
    """steamdump the files not cached yet; a file the bundles lack gets a .missing marker (monster_varieties.py's rule)."""
    todo = [p for p in sorted(set(paths)) if p and not os.path.exists(cached(p)) and not os.path.exists(cached(p) + ".missing")]
    if not todo:
        return
    os.makedirs(CACHE, exist_ok=True)
    for line in dat.extractor.dump(BUNDLES, CACHE, todo):
        if line.endswith(": not found"):
            open(cached(line[:-len(": not found")]) + ".missing", "w").close()


def read_text(path):
    f = cached(path)
    if not os.path.exists(f):
        return None
    b = open(f, "rb").read()
    if b[:2] in (b"\xff\xfe", b"\xfe\xff"):
        return b.decode("utf-16")
    if len(b) > 3 and b[1] == 0 and b[3] == 0:
        return b.decode("utf-16-le")
    return b.decode("utf-8-sig", "replace")


def extends_of(text):
    names = []
    for m in re.finditer(r'^\s*extends\s+(.+)$', text or "", re.M):
        names += [n for n in re.findall(r'"([^"]+)"', m.group(1)) if n != "nothing"]
    return names


def block(text, name):
    """The body of the first top-level `name { ... }` block, quoted strings kept whole, or None."""
    m = re.search(r'^\s*' + re.escape(name) + r'\s*\{', text or "", re.M)
    if not m:
        return None
    i, depth, quote = m.end(), 1, None
    while i < len(text) and depth:
        c = text[i]
        if quote:
            if c == "\\":
                i += 1
            elif c == quote:
                quote = None
        elif text.startswith("//", i):
            i = text.find("\n", i)
            if i < 0:
                break
        elif c in "'\"":
            quote = c
        elif c == "{":
            depth += 1
        elif c == "}":
            depth -= 1
        i += 1
    return text[m.end():i - 1] if depth == 0 else None


def json_list(body):
    m = re.search(r"\banimations\s*=\s*'(.*?)'", body or "", re.S)
    if not m:
        return []
    try:
        v = json.loads(m.group(1))
        return v if isinstance(v, list) else []
    except ValueError:
        return None


# ---- .ot: slow_animations_go_to_idle and the stats -------------------------------------------------------------------

def ot_chain(roots):
    """The .ot files of a variety's types (dat.ot_roots), child first, each extends chain walked depth first (the client loads parents first, so
    the first value found child-first is the one in force)."""
    out, todo, seen = [], list(reversed(roots)), set()
    while todo:
        p = todo.pop(0)
        if p in seen:
            continue
        seen.add(p)
        fetch([p + ".ot"])
        t = read_text(p + ".ot")
        if t is None:
            continue
        out.append(t)
        todo = extends_of(t) + todo
    return out


def ot_bool(chain, section, key):
    for t in chain:
        body = block(t, section)
        if body and (m := re.search(r'\b' + re.escape(key) + r'\s*=\s*(\w+)', body)):
            return m.group(1).lower() in ("true", "1")
    return None


def ot_stat(chain, stat):
    """A stat of the Stats sections, child first. `set_<stat>` is the same stat (BaronHumanForm.ot and Boss3.ot put it back to 0
    that way: "Set to 1 in Monster.ot")."""
    for t in chain:
        body = block(t, "Stats")
        if body and (m := re.search(r'^\s*(?:set_)?' + re.escape(stat) + r'\s*=\s*(-?\d+)', body, re.M)):
            return int(m.group(1))
    return None


# ---- .act -------------------------------------------------------------------------------------------------------------

TOKENS = re.compile(r'//[^\n]*|/\*.*?\*/|"(?:\\.|[^"\\])*"|[A-Za-z_@][A-Za-z_0-9:@]*|-?\d+(?:\.\d+)?|[^\s]', re.S)
NUMERIC = {"weight", "speed", "attack_time", "min_speed", "max_speed", "min_duration", "max_duration", "max_slow_time",
           "variation"}


def tokens(text):
    return [m.group(0) for m in TOKENS.finditer(text or "") if not m.group(0).startswith(("//", "/*"))]


def pool_of(value):
    """The entries of an ACT animation string: "a:weight=2, b" -> [{"clip": "a", "weight": 2}, {"clip": "b"}]; unknown
    modifiers are kept as text under "other"."""
    entries = []
    for part in value.split(","):
        part = part.strip()
        if not part:
            continue
        name, *mods = [p.strip() for p in part.split(":")]
        e = {"clip": name}
        for mod in mods:
            key, _, v = [x.strip() for x in mod.partition("=")]
            if key in NUMERIC:
                try:
                    e[key] = float(v) if "." in v else int(v)
                except ValueError:
                    e.setdefault("other", []).append(mod)
            else:
                e.setdefault("other", []).append(mod)
        entries.append(e)
    return entries


def act_statement(toks, i, keys):
    """Reads the `Key = value;` statement at toks[i] into keys; returns the index after it."""
    t = toks[i]
    end = i + 2
    while end < len(toks) and toks[end] != ";":
        end += 1
    expr = toks[i + 2:end]
    entry = {}
    parts, cur = [], []
    for x in expr:
        if x == "then":
            parts.append(cur)
            cur = []
        else:
            cur.append(x)
    parts.append(cur)
    pools = []
    for p in parts:
        q = [x for x in p if x.startswith('"')]
        if q:
            v = q[0][1:-1]
            if v.startswith("@"):
                entry["ref"] = v[1:]
                pools.append([])
            elif v == "delete":
                pools.append(None)
            else:
                pools.append(pool_of(v))
        elif p and p[0].startswith("@"):
            entry["ref"] = p[0][1:]
            pools.append([])
    if pools and pools[0] is None:
        keys.pop(t, None)
    elif pools:
        entry["pool"] = pools[0]
        if len(pools) > 1:
            entry["then"] = [p for p in pools[1:] if p]
        keys[t] = entry
    return end + 1


def act_block(toks, i, keys, stance=None, stance_keys=None, meta=None, stance_meta=None):
    """Reads the statements of the block whose body starts at toks[i] (after its "{") into keys, up to its "}"; returns
    the index after it. A nested `stance Name ["wildcard"] { ... }` block is read into stance_keys when Name is the
    stance asked for (its keys apply in that stance only, over the ones outside it); any other nested block is skipped.
    A statement `then "pool";` after `Key = "pool";` is a further part of that key (the statement parser 0x142937c90
    reads `then` at 0x14293864f: Frog.act's `Melee = "attack1"; then "attack2";`), kept in its "then" as the inline
    form is. `movement_speed N` (the same parser, 0x142937fb7) goes into meta["movement_speed"]."""
    last = None
    while i < len(toks):
        t = toks[i]
        if t == "}":
            return i + 1
        if t == "{":
            j = i - 1
            if j >= 0 and toks[j].startswith('"'):
                j -= 1
            name = toks[j] if j >= 1 and toks[j - 1] == "stance" else None
            if stance is not None and stance_keys is not None and name == stance:
                i = act_block(toks, i + 1, stance_keys, meta=stance_meta)
                continue
            d = 1
            i += 1
            while i < len(toks) and d:
                d += (toks[i] == "{") - (toks[i] == "}")
                i += 1
            continue
        if t == "movement_speed" and i + 1 < len(toks) and re.fullmatch(r"-?\d+(?:\.\d+)?", toks[i + 1]):
            if meta is not None:
                meta["movement_speed"] = float(toks[i + 1])
            i += 2
            continue
        if t == "then" and last is not None and i + 1 < len(toks) and toks[i + 1].startswith('"'):
            v = toks[i + 1][1:-1]
            if last in keys and not v.startswith("@") and v != "delete":
                keys[last].setdefault("then", []).append(pool_of(v))
            i += 2
            continue
        if re.fullmatch(r"[A-Za-z_][A-Za-z_0-9:]*", t) and i + 1 < len(toks) and toks[i + 1] == "=":
            last = t
            i = act_statement(toks, i, keys)
            continue
        i += 1
    return i


def act_movement_speed(text, stance=None):
    """The ACT's `movement_speed` in force for a stance: the stance block's, else the animated_object's (inside its block
    or after it, as Frog.act writes it), else None. The value is in world units per second (Pathfinding speeds are in
    those units; a cell is 250/23 units, 0x1421a3680)."""
    toks = tokens(text)
    top, inner = None, {}
    depth, i, current = 0, 0, None
    while i < len(toks):
        t = toks[i]
        if t == "{":
            j = i - 1
            if j >= 0 and toks[j].startswith('"'):
                j -= 1
            current = toks[j] if depth == 1 and j >= 1 and toks[j - 1] == "stance" else current
            depth += 1
        elif t == "}":
            depth -= 1
            if depth <= 1:
                current = None
        elif t == "movement_speed" and i + 1 < len(toks) and re.fullmatch(r"-?\d+(?:\.\d+)?", toks[i + 1]):
            if depth <= 1:
                top = float(toks[i + 1])
            elif current is not None:
                inner.setdefault(current, float(toks[i + 1]))
            i += 1
        i += 1
    return inner.get(stance, top) if stance else top


def act_keys(path, seen=None, stance=None):
    """{key: {"pool": [...], "then": [[...], ...] (optional), "ref": "@Key" (optional)}} of an ACT's top-level
    statements, with its parent ACT's keys under it. With a stance (MonsterVarieties `Stance`, the one the client creates
    the monster in: the Flesh Larva's "stance2"), the keys of that `stance` block replace the top-level ones of the same
    name; other stance blocks are skipped. The ACT grammar (a stance block inherits the keys outside it) is the client's
    parser's (0x142937c90; PORTING-POE2.md "Hit timing from animation data", the player's ACTs)."""
    seen = seen or set()
    if path in seen:
        return {}
    seen.add(path)
    fetch([path])
    text = read_text(path)
    if text is None:
        return {}
    keys = {}
    if (m := re.search(r'^\s*parent\s+"([^"]+)"', text, re.M)):
        keys.update(act_keys(m.group(1), seen, stance))
    return act_keys_of_text(text, keys, stance)


def act_keys_of_text(text, keys=None, stance=None):
    """act_keys on an ACT's text, over the parent's keys given in keys."""
    keys = {} if keys is None else keys
    toks = tokens(text)
    # The animated_object's body: the first { after animated_object.
    try:
        start = toks.index("{")
    except ValueError:
        return keys
    stance_keys = {}
    act_block(toks, start + 1, keys, stance, stance_keys)
    keys.update(stance_keys)
    # @Key references, resolved against the same ACT (in a stance, against its keys over the others).
    for k, e in list(keys.items()):
        ref, hops = e.get("ref"), 0
        while ref and hops < 8:
            target = keys.get(ref)
            if not target:
                break
            e["pool"] = target.get("pool", [])
            if "then" in target:
                e["then"] = target["then"]
            ref = target.get("ref")
            hops += 1
    return keys


def act_stance_names(path, seen=None):
    """The names of the `stance` blocks of an ACT and its parents."""
    seen = set() if seen is None else seen
    if path in seen:
        return set()
    seen.add(path)
    fetch([path])
    text = read_text(path)
    if text is None:
        return set()
    toks = tokens(text)
    names = {toks[i + 1] for i, t in enumerate(toks[:-2]) if t == "stance" and (toks[i + 2] == "{" or toks[i + 2].startswith('"'))}
    if (m := re.search(r'^\s*parent\s+"([^"]+)"', text, re.M)):
        names |= act_stance_names(m.group(1), seen)
    return names


def act_stance_order(path, seen=None):
    """The names of the `stance` blocks of an ACT in the order the client numbers them (0 is the ACT's top level): its parent's, then its own new ones."""
    seen = set() if seen is None else seen
    if path in seen:
        return []
    seen.add(path)
    fetch([path])
    text = read_text(path)
    if text is None:
        return []
    names = act_stance_order(m.group(1), seen) if (m := re.search(r'^\s*parent\s+"([^"]+)"', text, re.M)) else []
    toks = tokens(text)
    for i, t in enumerate(toks[:-2]):
        if t == "stance" and (toks[i + 2] == "{" or toks[i + 2].startswith('"')) and toks[i + 1] not in names:
            names.append(toks[i + 1])
    return names


def stance_number(paths, stance):
    """The number of a stance in the first ACT, as the Actor's creation data names it (0x14254467f); None when that has no such stance."""
    names = [n.lower() for n in act_stance_order(paths[0])] if paths else []
    return names.index(stance.lower()) + 1 if stance and stance.lower() in names else None


def act_all(paths, stance=None):
    """act_keys of a variety's ACTFiles together: the first file's of a name, as the server takes them."""
    out = {}
    for p in paths:
        for k, e in act_keys(p, stance=stance).items():
            out.setdefault(k, e)
    return out


def stance_acts(paths, stance, acts):
    """{stance: {key: its entry there, null when it has none}} where another stance than `stance`, whose keys `acts` are, plays a key
    otherwise ("stanceActs" above). "stance1" is the way back out of a creation stance: the top level's keys, with a block of that name."""
    names = {n for p in paths for n in act_stance_names(p)} | ({"stance1"} if stance else set())
    out = {}
    for n in sorted(names - {stance}):
        there = act_all(paths, n)
        if other := {k: there.get(k) for k in sorted(acts.keys() | there.keys()) if there.get(k) != acts.get(k)}:
            out[n] = other
    return out


def clips_of(acts):
    """The clips the keys' pools and `then` parts name."""
    return {x["clip"] for e in acts.values() if e for p in [e.get("pool", [])] + e.get("then", []) for x in p}


def act_stance_keys(paths):
    """{stance: [the keys it adds to the ACTs' top-level ones]} ("stances" above)."""
    def keys(stance):
        return {k for p in paths for k in act_keys(p, stance=stance)}
    top = keys(None)
    return {n: added for n in sorted({n for p in paths for n in act_stance_names(p)}) if (added := sorted(keys(n) - top))}


# ---- .ao / .amd ---------------------------------------------------------------------------------------------------------

def ao_chain(ao):
    """The .ao texts of the chain, child first (an .ao names its parents without the extension)."""
    out, todo, seen = [], [ao], set()
    while todo:
        p = todo.pop(0)
        if p in seen:
            continue
        seen.add(p)
        fetch([p])
        t = read_text(p)
        if t is None:
            continue
        out.append((p, t))
        todo = [e if e.endswith(".ao") else e + ".ao" for e in extends_of(t)] + todo
    return out


def text_views(body):
    """The AnimationController's statement views: `view_of = "clip"` starts one, `view_name = "name"`, `view_begin = ms`,
    `view_end = ms` complete it (the .ao reader 0x141d4d660 reads view_of / view_name, 0x141d50900 the rest: view_begin
    must not pass the source's length and leaves length − begin, view_end ≥ begin leaves end − begin; whole ms, as the
    .amd's lengths). {name: {"of", "begin" (ms), "end" (ms, optional)}}; the JSON form ("view": {"of", "begin", "end"}
    in seconds) is read by rig() itself. `view_exclude_event = "SoundEvent"` names an event type ("SoundEventType" in the JSON) the
    view does not take over from its source ("exclude"): the source's own .ao events are the view's otherwise
    (inherited_events; MercurialArmourCaster.ao's attack_enrage_01 keeps attack_01's contact). WerewolfProwler.ao's howl_01b (its Frenzy) and SkeletonBasic.ao's
    spellcast_unarmed_01_fire / attack_bow_lightning_01 are such views."""
    head = (body or "").split("animations", 1)[0]
    out, cur = {}, None
    for m in re.finditer(r'\b(view_of|view_name|view_begin|view_end|view_exclude_event)\s*=\s*("([^"]*)"|-?\d+)', head):
        key, raw, text = m.group(1), m.group(2), m.group(3)
        if key == "view_of":
            cur = {"of": text}
        elif cur is None:
            continue
        elif key == "view_name":
            out.setdefault(text, cur)
        elif key == "view_exclude_event":
            cur.setdefault("exclude", []).append(text)
        elif key == "view_begin":
            cur["begin"] = int(raw)
        else:
            cur["end"] = int(raw)
    return out


def amd_of(chain):
    for _, t in chain:
        body = block(t, "AnimationController")
        if body and (m := re.search(r'\bmetadata\s*=\s*"([^"]+)"', body)):
            return m.group(1)
    return None


def root_at(samples, length, ms):
    """The clip's root motion (units ahead) at a time: its samples lie evenly over the clip, straight between two (0x1421bb4b0)."""
    if len(samples) < 2 or length <= 0:
        return 0.0
    at = min(max(ms / length, 0.0), 1.0) * (len(samples) - 1)
    i = min(int(at), len(samples) - 2)
    return samples[i] + (samples[i + 1] - samples[i]) * (at - i)


def move_of(event, samples, length, begin=0):
    """One MoveEventType event as "moves" has it; None when its data is not the form the client's parser reads.
    `samples` and `length` are the source clip's, `begin` where a view of it starts (ms)."""
    d = str(event.get("data") or "").split()
    if len(d) < 7 or not isinstance(event.get("end_time"), (int, float)):
        return None
    start, end = int(round(event["time"] * 1000)), int(round(event["end_time"] * 1000))
    if end <= start:
        return None
    scale = float(d[7]) if len(d) > 7 else 1.0
    pos = event.get("position")
    pos = [float(x) for x in pos] if isinstance(pos, list) and len(pos) == 3 else [0.0, 0.0, 0.0]
    if any(pos):
        path = [[start, 0.0], [end, round(-pos[1] * scale, 2)]]
    else:
        step = length / (len(samples) - 1) if len(samples) > 1 and length > 0 else 0
        inner = [k * step - begin for k in range(len(samples))] if step else []
        times = [start] + [t for t in inner if start < t < end] + [end]
        zero = root_at(samples, length, begin + start)
        path = [[round(t, 1), round((root_at(samples, length, begin + t) - zero) * scale, 2)] for t in times]
        if not any(u for _, u in path):
            path = [[start, 0.0], [end, 0.0]]
    return {"from": start, "to": end, "mode": d[3], "path": path,
            **({"turns": True} if d[1] == "1" else {}), **({"toTarget": True} if d[2] == "1" else {}),
            **({"dash": True} if d[4] == "1" else {}), **({"push": int(d[5])} if d[5] != "0" else {}),
            **({"side": round(pos[0] * scale, 2)} if pos[0] else {})}


COURSE, LEAST_COURSE = 24, 20    # steps of a glide's course; units (some two cells) its root must move to have one
GLIDE_ENDS = ("DontPlace", "ThreatRange", "MaximumActionDistance", "Specified")


def glide_of(event, samples, length, begin=0):
    """One PathfindActionComponentType event; None when it goes no way; ValueError when its data is not the form the client's parser
    0x142083930 reads. The base
    action starts it for players and monsters alike (0x141d7ca50, event kind 0x2d): the object is carried towards the action's aim
    along a path it can walk, by itself, as the client is sent nothing. `samples`, `length` and `begin` as in move_of.
    The data: units, tolerance, direction, _, _, back, input, _, conditional, _, faces, curved, _, [facing],
    [curve: a count, then time, value and kind of each point], how it ends, [cells of "Specified"], degrees.
    The fifth of the ten words after the direction (0x142083930: the event's +0xd0; 0x141ed7810: +0x78 of the action's glide) has a faster action
    go less far; it is 1 in every player clip, so the server takes it as given.
    "units" ahead: the data's, else how far the clip moves its root from the event's start to its end (0x141ed54e0). "curve":
    [[share of the event's time, speed], ...]. "end": how it is placed by the target
    (Specified: "cells" from it). "course": the share of the root's way behind it at COURSE even steps of the event's time, by which
    the client's pace goes (filmed on 2026-12-27, not read); none for a root that hardly moves. "back": away from the aim. "input": along the held direction. "conditional": only while a byte
    of the playing animation is set, whose meaning is not read."""
    d = str(event.get("data") or "").split()
    unreadable = ValueError(f"unreadable PathfindActionComponentType data {event.get('data')!r}")
    if len(d) < 14 or not isinstance(event.get("end_time"), (int, float)):
        raise unreadable
    try:
        units, flags, at = float(d[0]), [int(w) for w in d[3:13]], 13 + (d[10] == "1")
        curve = []
        if flags[8]:
            count, at = int(d[at]), at + 1
            curve = [[float(d[at + 3 * i]), float(d[at + 3 * i + 1])] for i in range(count)]
            at += 3 * count
        end = d[at]
        cells = int(float(d[at + 1])) if end == "Specified" else None
    except (IndexError, ValueError):
        raise unreadable from None
    if end not in GLIDE_ENDS or curve and (len(curve) < 2 or curve[-1][0] <= curve[0][0]):
        raise unreadable
    start, stop = int(round(event["time"] * 1000)), int(round(event["end_time"] * 1000))
    if stop <= start:
        return None
    zero = root_at(samples, length, begin + start)
    whole = root_at(samples, length, begin + stop) - zero
    if units <= 0:
        units = abs(whole)
    if units <= 0:
        return None
    course = [round((root_at(samples, length, begin + start + (stop - start) * k / COURSE) - zero) / whole, 3) for k in range(COURSE + 1)] \
        if abs(whole) >= LEAST_COURSE else None
    first, last = (curve[0][0], curve[-1][0]) if curve else (0, 1)
    return {"from": start, "to": stop, "units": round(units, 2), "end": end,
            **({"cells": cells} if cells is not None else {}),
            **({"curve": [[round((t - first) / (last - first), 5), round(v, 5)] for t, v in curve]} if curve else {}),
            **({"course": course} if course else {}),
            **({"back": True} if flags[2] else {}), **({"input": True} if flags[3] else {}),
            **({"conditional": True} if flags[5] else {})}


def table_charges():
    """{its number, _0 (a table_charge skill's "skillId"): how its charge runs} of TableCharge. The client never starts a skill
    whose number has no row (57, Siro's TCGemlingBossBloodHuntEmpowered: 0 of 11 uses). Shown by the client
    (2026-12-26): "start" plays ChargeStart first, "speed" is in world units a second (_1 over _2: 5.3 cells a frame of 1/30 s seen), "past" the cells past the target its
    aim lies. The run itself goes at the actor's own movement speed with "haste" percent more (_18), which grows by "hasteASecond" (_20) up to
    "hasteMost" (_19) (1.0 0x141c90130; recorded 59.5, 159 and 26 cells a second for 45 + 32 %, 32 + 400 % and 16 + 65 %); "speed" paces its clip. "near" and "far" are the least and the most distance its action starts from (byte 0x3e and 0x42 of the row, read by the
    class in the 1.0 client, 0x14169e600 and 0x14169e620). "push": the direction its run pushes bodies in (_31, 1.0.1 0x141c9f5ed: 1 forward, 2 sideways;
    without it straight away). "onward" (_13): past its goal the run goes on until its clip's loop is over (0x141c9fa30, 0x141c9f690, 0x141c9e8c0; the clip stood at its
    end in 16 recorded runs); "through" (_12): a hit on its target does not stop it (0x141c9fb70); "passes" (_29 not set): no actor does (0x141c9f1b0); "reach" (_23): the
    cells round it its hit takes (0x141c9fad0); "length" (_1, world units) and "takes" (_2): what its clip's pace is reckoned from (0x141ca00c0)."""
    return {str(r["_0"]): {"start": bool(r["_3"]), "speed": round(r["_1"] / r["_2"], 1), "past": r["_10"],
                              "near": r["_8"], "far": r["_9"],
                              "haste": r["_18"], "hasteMost": r["_19"], "hasteASecond": r["_20"],
                              # (-1 and 3 are taken for 2, as 0x141c9f5f4 does.)
                              **({"onward": True} if r["_13"] else {}), "through": bool(r["_12"]), **({} if r["_29"] else {"passes": True}), "reach": r["_23"], "length": round(r["_1"], 1), "takes": round(r["_2"], 3),
                              **({"push": 2 if r["_31"] in (-1, 3) else r["_31"]} if r["_31"] else {})} for r in dat.table("TableCharge")}


def amd_clips(amd):
    """{clip: (length ms, [(event, ms), ...], [root motion sample, ...])} of a rig .amd (version 5 text: a count line, then
    per clip "<name>" / once|loop|loopnoint / <length ms> / <event count> / per event "<name>" / <ms> / "<x y z>", then the
    root motion (a count and that many units ahead) and one more line)."""
    fetch([amd])
    text = read_text(amd)
    if text is None:
        return None
    lines = [l.strip() for l in text.replace("\r", "").split("\n")]
    out, i = {}, 0
    while i < len(lines):
        m = re.fullmatch(r'"([^"]+)"', lines[i])
        if m and i + 3 < len(lines) and lines[i + 1] in ("once", "loop", "loopnoint") and lines[i + 2].isdigit() \
                and lines[i + 3].isdigit():
            events, j = [], i + 4
            for _ in range(int(lines[i + 3])):
                if j + 2 >= len(lines):
                    break
                if lines[j + 1].lstrip("-").isdigit():
                    events.append((lines[j].strip('"'), int(lines[j + 1])))
                j += 3
            root = lines[j].split() if j < len(lines) else []
            root = [float(x) for x in root[1:]] if root and root[0].isdigit() and int(root[0]) == len(root) - 1 else []
            out[m.group(1)] = (int(lines[i + 2]), events, root)
            i = j
        else:
            i += 1
    if len(lines) < 2 or not lines[1].isdigit() or int(lines[1]) != len(out):
        return None
    return out


def strike_shares(effects, wanted):
    """{GrantedEffects Id: {"effect", "shares"}} of the effects with further stat sets ("strikeShares" above)."""
    sets, multipliers = dat.table("GrantedEffectStatSets"), {}
    for r in dat.table("GrantedEffectStatSetsPerLevel"):
        multipliers.setdefault(r["StatSet"], set()).add(r["BaseMultiplier"])

    def only(s):
        values = multipliers.get(s) or {0}
        return next(iter(values)) if len(values) == 1 else None     # by level: not read

    out = {}
    for e in sorted(wanted):
        further = effects[e]["AdditionalStatSets"] or []
        main = only(effects[e]["StatSet"]) if further else None
        if main is None or main <= -10000:
            continue
        shares = [10000 + main]
        for s in further:
            own = only(s)
            if own is None or main and own and not sets[s]["UseSetAttackMulti"]:
                shares.append(None)
            else:
                shares.append(10000 + (own if own or sets[s]["UseSetAttackMulti"] else main))
        out[effects[e]["Id"]] = {"effect": e, "shares": shares}
    return out


def amd_motion(amd):
    """{clip: [units, ...]}: the root motion of a rig .amd, how far the clip has moved its root ahead at evenly spaced moments
    from its start to its end (the first of the two lines after a clip's events: a count, then the values)."""
    flat = (read_text(amd) or "").replace("\r", "")
    motion = {}
    for m in re.finditer(r'"([^"]+)"\s+(?:once|loop|loopnoint)\s+\d+\s+(\d+)\n', flat):
        at = m.end()
        for _ in range(3 * int(m.group(2))):
            at = flat.find("\n", at) + 1
        values = flat[at:flat.find("\n", at)].split()
        if len(values) > 2 and values[0].isdigit() and int(values[0]) == len(values) - 1:
            motion[m.group(1)] = [float(v) for v in values[1:]]
    return motion


TURNS = {"StartTargetUpdateEventType": "update", "StartFaceEventType": "face", "StartRotateEventType": "rotate"}

# What a view takes over of its source's own events, of the types read here.
VIEW_TYPES = ("StandardEventType", "MeleeTrailEventType", "MoveEventType", "PathfindActionComponentType", *TURNS)


def with_face_ends(events, length):
    """The events with an end for each StartFaceEventType: unlike the other turns it has none of its own (220 of 220 in the bosses' .ao
    files) but ends at the next EndFaceEventType, else with the clip (`length`, seconds)."""
    ends = sorted(e["time"] for e in events if isinstance(e, dict) and e.get("type") == "EndFaceEventType" and isinstance(e.get("time"), (int, float)))
    return [{**e, "end_time": next((t for t in ends if t >= e["time"]), length)}
            if isinstance(e, dict) and e.get("type") == "StartFaceEventType" and isinstance(e.get("time"), (int, float)) and "end_time" not in e else e
            for e in events]


def inherited_events(events, begin, end, exclude, types=VIEW_TYPES):
    """The events a view of [begin, end] (ms) takes over from its source, as the client copies them (0x14207cc50): both ends
    count; the times are counted from the view's begin, an end time is cut to its length (0x14207d5f0). `exclude` names the types
    left out; "StandardEvent" leaves out all of these alike (the mask 0x7ffefffc0001 at 0x14207cd30)."""
    if "StandardEvent" in exclude:
        return []
    out, at, length = [], begin / 1000, (end - begin) / 1000
    for e in events:
        if not isinstance(e, dict) or e.get("type") not in types or e["type"][:-len("Type")] in exclude \
                or not isinstance(e.get("time"), (int, float)) or not begin <= round(e["time"] * 1000, 3) <= end:
            continue
        until = e.get("end_time")
        out.append({**e, "time": e["time"] - at,
                    **({"end_time": min(until - at, length)} if isinstance(until, (int, float)) else {})})
    return out


def rig(ao):
    """The clips of an .ao as the client ends up with them: {clip: {"length", "events", "trail", "slow", "patterns"}},
    the rig .amd, and notes."""
    chain = ao_chain(ao)
    amd = amd_of(chain)
    notes = []
    if not amd:
        return None, None, ["no AnimationController metadata in the .ao chain"]
    base = amd_clips(amd)
    if base is None:
        return None, amd, [f"{amd}: unreadable or missing"]
    exclude = any(re.search(r'\bexclude_metadata_events\s*=\s*true\b', block(t, "AnimationController") or "") for _, t in chain)
    controller, melee, views = {}, {}, {}
    for path, t in chain:
        for name, v in text_views(block(t, "AnimationController")).items():
            # Statement views are in ms; the JSON form's are seconds.
            views.setdefault(name, {"of": v["of"], "begin": v.get("begin", 0) / 1000, "exclude": v.get("exclude", []),
                                    **({"end": v["end"] / 1000} if "end" in v else {})})
        listed = json_list(block(t, "AnimationController"))
        if listed is None:
            notes.append(f"{path}: unreadable AnimationController animations")
            listed = []
        for c in listed:
            if isinstance(c, dict) and c.get("name"):
                controller.setdefault(c["name"], c)
                if isinstance(c.get("view"), dict):
                    views.setdefault(c["name"], c["view"])
        mlist = json_list(block(t, "Melee"))
        for c in mlist or []:
            if isinstance(c, dict) and c.get("name"):
                melee.setdefault(c["name"], c.get("melee_data") or {})
    clips = {}
    for name in set(base) | set(views):
        own = [e for e in (controller.get(name) or {}).get("events") or [] if isinstance(e, dict)]
        if name in views:
            v = views[name]
            src = v.get("of")
            if src not in base:
                notes.append(f"view {name} of unknown clip {src}")
                continue
            length, whole, root = base[src][0], base[src][0], base[src][2]
            begin = int(round(float(v.get("begin", 0)) * 1000))
            end = int(round(float(v["end"]) * 1000)) if "end" in v else length
            clip_len, amd_events = end - begin, [(e, t - begin) for e, t in base[src][1] if begin <= t < end]
            own += inherited_events(with_face_ends((controller.get(src) or {}).get("events") or [], length / 1000), begin, end, v.get("exclude", []))
        else:
            clip_len, amd_events, root = base[name]
            begin, whole = 0, clip_len
        own = with_face_ends(own, clip_len / 1000)
        events = {} if exclude else {}
        if not exclude:
            for e, t in amd_events:
                events.setdefault(e, []).append(t)
        contact_at = [(t, None, None, None) for t in events.get("contact", [])]
        trail, slow, moves, glides, turns, placed = None, None, [], [], [], {}
        for e in own:
            if not isinstance(e.get("time"), (int, float)):
                continue
            ms = int(round(e["time"] * 1000))
            if e.get("type") == "StandardEventType" and e.get("name"):
                events.setdefault(e["name"], []).append(ms)
                if e["name"] == "contact":
                    at = e.get("position")
                    ref = e.get("contact_ref")
                    contact_at.append((ms, [float(at[0]), float(at[1])] if isinstance(at, list) and len(at) == 3 else None,
                                       [float(ref[0]), float(ref[1])] if isinstance(ref, list) and len(ref) == 3 and any(ref) else None,
                                       round(-float(at[2]), 2) + 0.0 if isinstance(at, list) and len(at) == 3 else None))
                elif e["name"] != "footstep" and isinstance(at := e.get("position"), list) and len(at) == 3:
                    ref = e.get("contact_ref")
                    second = ref[:2] if isinstance(ref, list) and len(ref) == 3 and any(ref) else []
                    placed.setdefault(e["name"], []).append((ms, [round(float(x), 2) for x in at[:2] + second]))
            elif e.get("type") in TURNS and isinstance(e.get("end_time"), (int, float)) and e["end_time"] > e["time"]:
                # How the object turns to its target meanwhile (client 0x141c1bff0, 0x141c16110), degrees a second:
                # target update "rate change _" (from rate to rate + change over the event), face "left range right" (right
                # -1: as left), 0 at once; rotate "degrees _": that far from where it looks, over the event.
                words = [float(w) for w in str(e.get("data") or "").split()]
                if words:
                    turns.append({"at": ms, "end": int(round(e["end_time"] * 1000)), "kind": TURNS[e["type"]], "data": words})
            elif e.get("type") == "MeleeTrailEventType" and trail is None and isinstance(e.get("end_time"), (int, float)):
                trail = [ms, int(round(e["end_time"] * 1000))]
            elif e.get("type") == "MoveEventType":
                if (move := move_of(e, root, whole, begin)) is not None:
                    moves.append(move)
                else:
                    notes.append(f"{name}: unreadable MoveEventType data {e.get('data')!r}")
            elif e.get("type") == "PathfindActionComponentType":
                try:
                    if (glide := glide_of(e, root, whole, begin)) is not None:
                        glides.append(glide)
                except ValueError as bad:
                    notes.append(f"{name}: {bad}")
        for k in events:
            events[k].sort()
        contact_at.sort(key=lambda c: c[0])
        at_of = {}
        for k, places in placed.items():     # one for each of the event's times, null for one without a place
            left = sorted(places, key=lambda c: c[0])
            at_of[k] = [left.pop(0)[1] if left and left[0][0] == ms else None for ms in events[k]]
        contact_ref, contact_up, contact_at = [c[2] for c in contact_at], [c[3] for c in contact_at], [c[1] for c in contact_at]
        if "slow_begin" in events and "slow_end" in events:
            slow = [events["slow_begin"][0], events["slow_end"][0]]
        patterns = []
        for p in (melee.get(name) or {}).get("damage_patterns") or []:
            keys = [[float(a), float(b)] for a, b in (p.get("key_frames") or []) if isinstance(a, (int, float))]
            patterns.append({
                "shape": p.get("shape"), "direction": p.get("direction", "Forward"),
                "rotation": float(p.get("rotation", 0)), "angle": float(p.get("angle", 0)),
                "length": float(p.get("length", 0)), "width": float(p.get("width", 0)),
                "xScale": float(p.get("x_axis_scale", 1)),
                "offset": [float(x) for x in p.get("offset", [0, 0])],
                "localOffset": [float(x) for x in p.get("local_offset", [0, 0])],
                "keys": keys, **({"stage": True} if p.get("increment_damage_stage") else {}),
                # The stat set of the action's effect this strike deals its damage by (0 the main one, n the n-th further
                # one; client 0x141d540e0). Left out when the pattern names none: the action's own, 0 for a plain Melee.
                # How many patterns before it keep whom they struck from this one.
                **({"excludes": p["previous_patterns_to_exclude_from"]} if p.get("previous_patterns_to_exclude_from") else {}),
                **({"set": p["damage_statset_index"]} if isinstance(p.get("damage_statset_index"), int) else {}),
                # Whom it has struck it pushes along before it: [pushiness_modifier, push_distance_limit in cells, 0 none].
                **({"push": [int(p.get("pushiness_modifier") or 0), int(p.get("push_distance_limit") or 0)]} if p.get("push_targets") else {}),
                **({"stays": True} if p.get("move_with_initiator") is False or p.get("is_detached") else {}),
                # When it begins, whether the swing's place and direction are taken anew (1.0.1, 0x141d67d50): 1 defer_damage_prediction, without
                # which they stay the start's; 2 update_target_direction, also when he stands where he stood; 4 always_face_target_location,
                # by the action's target cell and not by the way his body faces.
                **({"anew": anew} if (anew := sum(n for k, n in (("defer_damage_prediction", 1), ("update_target_direction", 2),
                                                                ("always_face_target_location", 4)) if p.get(k) is True)) else {})})
        clips[name] = {"length": clip_len, **({"events": events} if events else {}),
                       **({"contactAt": contact_at} if any(contact_at) else {}),
                       **({"contactUp": contact_up} if any(contact_up) else {}), **({"at": at_of} if at_of else {}),
                       **({"contactRef": contact_ref} if any(contact_ref) else {}), **({"trail": trail} if trail else {}),
                       **({"slow": slow} if slow else {}), **({"moves": sorted(moves, key=lambda m: m["from"])} if moves else {}),
                       **({"glides": sorted(glides, key=lambda g: g["from"])} if glides else {}),
                       **({"root": [round(u, 3) for u in root]} if root and name not in views else {}),
                       # Where a target update takes the action's aim along to its target (its third word 1). (Not only of a clip with a "contact":
                       # a melee swing strikes by its patterns, a trigger by events of other names, and they turn alike.)
                       **({"aims": aims} if (aims := [[t["at"], t["end"], *(t["data"] + [0.0])[:2]] for t in turns
                          if t["kind"] == "update" and len(t["data"]) > 2 and t["data"][2] == 1]) else {}),
                       # Where it turns the object alone: [from ms, to ms, left, range, right] (a clip that moves its object has them in "turns").
                       **({"faces": faces} if (faces := [[t["at"], t["end"], *((t["data"] + [0.0, -1.0][len(t["data"]) - 1:])[:3] if t["kind"] == "face" else [t["data"][0], 0.0, -1.0])]
                          for t in turns if t["kind"] == "face" or t["kind"] == "update" and not any(t["data"][1:3])]) and not moves else {}),
                       # Only a clip that moves its object needs its turns.
                       **({"turns": turns} if moves and turns else {}), **({"patterns": patterns} if patterns else {})}
    return clips, amd, notes


# ---- Animation.dat ----------------------------------------------------------------------------------------------------

def fallbacks(animation):
    """{Id: fallback Id} of Animation.dat: the row column at +0xa (the shared schema calls it Mainhand_AnimationKey). The
    ACT lookup 0x141e63680 binary-searches the actor's stance entries for the asked row; when the ACT lacks it, it reads
    the row's +0xa (0x141e63905), turns the reference into a row index (0x14261af40: (ptr − base) / 0x6a) and looks that
    up instead, recursively; with no fallback nothing plays (PlayAnimation 0x141e66040 returns at 0x141e66237). Live
    (logs/hit-timing-session3.log, poe2-hit-timing.js on PlayAnimation): MeleeUrchin1's and SlingUrchin1's MeleeCombo
    (row 749) played row 1 Melee, Fungus zombies' DeathWhileMoving played Death."""
    return {r["Id"]: animation[r["Mainhand_AnimationKey"]]["Id"] for r in animation
            if r["Mainhand_AnimationKey"] is not None}


def class_defaults(animation, effects):
    """A function effect -> the Animation Id the client asks for a GrantedEffects row that names no Animation, for the
    action classes whose default was read; None for any other.

    The action start 0x141a4a500 (reached by these classes' own starts) takes the row from 0x141a4df00 (attacks through
    0x141a48200 -> 0x141a4ef50, which then picks the hand): the skill's Animation when set, else the class's vtable
    +0x720, else Channel / SpellAreaOfEffect / Melee / Idle by the skill's kind. The classes (ActionTypes Id, registered
    by name through 0x14198dcd0 with their factory):
    - Melee (factory 0x1413d40d0, vtable 0x14321e7c0): +0x720 is 0x140108820, row 1 Melee;
    - MonsterProjectileWeapon (factory 0x141465970, vtable 0x14348b038, start 0x141bfab70 -> 0x141b17400 -> 0x141a4a500):
      +0x720 is 0x141bfae90: SpectralThrow (row 119) when the skill's animation_effect_variation (stat 0x514) is 1, else
      Throw (row 56);
    - MonsterProjectileSpell (factory 0x14144a3a0, vtable 0x143486888, start 0x141becbc0 -> 0x141b17400): the constructor
      keeps the MonsterProjectileSpell.dat row whose Id is the skill's monster_projectile_variation (stat 0x329;
      0x14144a53d) at +0x6a0, and +0x720 (0x141becdb0) is that row's Animation (+0x14).
    ShieldCharge (vtable 0x1434addf8) and TableCharge return 0 from +0x720 and play their own rows (live: PaleFrog1's
    charge asked ChargeEnd, row 11, on arrival); the curse classes (TemporalChains, Enfeeble, ChaosWeakness: +0x720 is
    0x1413e4520, SpellBuff) start through 0x141a4a500 only when their +0x480 is set (0x141b0cb60), so neither is listed."""
    import dat as _dat
    active = _dat.table("ActiveSkills")
    action_types = _dat.table("ActionTypes")
    stat_ids = [r["Id"] for r in _dat.table("Stats")]
    set_rows = _dat.table("GrantedEffectStatSets")
    spell_rows = {r["Id"]: r for r in _dat.table("MonsterProjectileSpell")}
    ids = {r["Id"]: i for i, r in enumerate(animation)}

    def constant(effect, stat):
        s = effects[effect]["StatSet"]
        if s is None:
            return None
        names = [stat_ids[k] for k in set_rows[s]["ConstantStats"] or []]
        return set_rows[s]["ConstantStatsValues"][names.index(stat)] if stat in names else None

    def default(effect):
        a = effects[effect]["ActiveSkill"]
        if a is None or active[a]["ActionType"] is None:
            return None
        cls = action_types[active[a]["ActionType"]]["Id"]
        if cls == "Melee":
            return animation[1]["Id"]
        if cls == "MonsterProjectileWeapon":
            return "SpectralThrow" if constant(effect, "animation_effect_variation") == 1 else "Throw"
        if cls == "MonsterProjectileSpell":
            variation = constant(effect, "monster_projectile_variation")   # 1.0 has it as the effect's SkillID only
            row = spell_rows.get(effects[effect]["SkillID"] if variation is None else variation)
            return animation[row["Animation"]]["Id"] if row and row.get("Animation") is not None else None
        return None
    assert "Throw" in ids and "SpectralThrow" in ids and animation[1]["Id"] == "Melee"
    return default


# The action classes by the function at vtable +0x800 of Steam build 27491293 (26744644's +0x720), which gives the row a
# skill without an Animation asks for. Registered by name through 0x141c25dc0.
GEOMETRY = {"GeometryAttack", "GeometrySpell"}
PROJECTILES = {"GeometryProjectiles", "GeometryProjectilesAttack"}
CHARGES = {"TableCharge", "ShieldCharge"}
BY_KIND = {"CastGroundEffect", "SummonSpecificMonsters", "EmptyActionAttack", "EmptyActionSpell", "EffectDrivenAttack",
           "EffectDrivenSpell", "TriggerBeam", "ExecuteGEAL"}


def asked_keys(animation, effects):
    """A function effect -> the Animation Id the client asks for a GrantedEffects row that names none, for the classes
    class_defaults leaves out; None for one that was not read (its kind goes on unchecked). Build 27491293:
    - GEOMETRY: 0x141c30220: row 38 SpellAreaOfEffect for a spell (+0x10 = 1), 13 GroundSlam for an attack (0), else 0
      Idle. Live 2026-12-26: Siro's GAGemlingBossGemBlastSlam asked GroundSlam, his GSGemlingBossGemBlast
      SpellAreaOfEffect ("PeekCombo failed", 0x142226580, names the row the ACT lacks);
    - PROJECTILES: 0x141cfc9c0: 36 SpellProjectile for a spell, else 1 Melee;
    - MonsterMortar: 0x141f763b0: the Animation of the skill's MonsterMortar row (+0x1c);
    - CHARGES: 0x141c8f200: 10 Charge (154 ChargeStart with a wind-up);
    - BY_KIND: 0, and the action's start takes the kind's: SpellAreaOfEffect, Melee or Idle (class_defaults; a channelled
      skill's is not listed)."""
    import dat as _dat
    active = _dat.table("ActiveSkills")
    action_types = _dat.table("ActionTypes")
    types = [r["Id"] for r in _dat.table("ActiveSkillType")]
    stat_ids = [r["Id"] for r in _dat.table("Stats")]
    set_rows = _dat.table("GrantedEffectStatSets")
    mortars = {r["Id"]: r for r in _dat.table("MonsterMortar")}

    def asked(effect):
        e = effects[effect]
        a = e["ActiveSkill"]
        if a is None or active[a]["ActionType"] is None:
            return None
        cls = action_types[active[a]["ActionType"]]["Id"]
        own = {types[t] for t in (active[a]["ActiveSkillTypes"] or []) + (e["AddedActiveSkillTypes"] or [])
               if t not in (e["ExcludedActiveSkillTypes"] or [])}
        kind = 0 if "Attack" in own else 1 if "Spell" in own else 2
        if cls in GEOMETRY:
            return ("GroundSlam", "SpellAreaOfEffect", "Idle")[kind]
        if cls in PROJECTILES:
            return "SpellProjectile" if kind == 1 else "Melee"
        if cls in CHARGES:
            return "Charge"
        if cls == "MonsterMortar":
            s = e["StatSet"]
            constants = {} if s is None else dict(zip([stat_ids[k] for k in set_rows[s]["ConstantStats"] or []],
                                                      set_rows[s]["ConstantStatsValues"] or []))
            row = mortars.get(constants.get("skill_behaviour_variation", e["SkillID"]))
            return animation[row["Animation"]]["Id"] if row and row["Animation"] is not None else None
        if cls in BY_KIND and "Channel" not in own:
            return ("Melee", "SpellAreaOfEffect", "Idle")[kind]
        return None
    assert [animation[i]["Id"] for i in (1, 10, 13, 36, 38)] == ["Melee", "Charge", "GroundSlam", "SpellProjectile", "SpellAreaOfEffect"]
    return asked


# ---- main -------------------------------------------------------------------------------------------------------------

def prefetch(roots, children):
    """Fetches a tree of files level by level, one steamdump run per level (a run per file took ~5 s)."""
    level, seen = set(roots), set()
    while level:
        fetch(level)
        seen |= level
        nxt = set()
        for p in level:
            if (t := read_text(p)) is not None:
                nxt |= set(children(p, t))
        level = nxt - seen


def main():
    varieties = sorted(v["id"] for v in variety_files.load())
    table = {r["Id"]: r for r in dat.table("MonsterVarieties")}
    rows = [table[v] for v in varieties if v in table]
    roots = dat.ot_roots(rows)
    prefetch({t + ".ot" for types in roots.values() for t in types}, lambda p, t: [e + ".ot" for e in extends_of(t)])
    prefetch({a for r in rows for a in r["ACTFiles"] or []},
             lambda p, t: re.findall(r'^\s*parent\s+"([^"]+)"', t, re.M))

    def ao_children(p, t):
        out = [e if e.endswith(".ao") else e + ".ao" for e in extends_of(t)]
        body = block(t, "AnimationController")
        if body and (m := re.search(r'\bmetadata\s*=\s*"([^"]+)"', body)):
            out.append(m.group(1))
        return out if p.endswith(".ao") else []
    prefetch({a for r in rows for a in r["AOFiles"] or []}, ao_children)
    animation = dat.table("Animation")
    effects = dat.table("GrantedEffects")
    class_default = class_defaults(animation, effects)
    asked_key = asked_keys(animation, effects)
    out = {"build": BUILD, "animations": {r["Id"]: [i, bool(r["_2"])] for i, r in enumerate(animation)},
           "fallbacks": fallbacks(animation), "rigs": {}, "varieties": {}, "gaps": []}
    rigs, struck = {}, set()
    for vid in varieties:
        row = table.get(vid)
        if row is None:
            out["gaps"].append({"variety": vid, "reason": "not a MonsterVarieties Id"})
            continue
        chain = ot_chain(roots[vid])
        acts = {}
        stance = row.get("Stance") or None
        act_speed = None
        for act in row["ACTFiles"] or []:
            for k, e in act_keys(act, stance=stance).items():
                acts.setdefault(k, e)
            if act_speed is None and (text := read_text(act)) is not None:
                act_speed = act_movement_speed(text, stance)
        aos = list(row["AOFiles"] or [])
        others = stance_acts(row["ACTFiles"] or [], stance, acts)
        wanted = clips_of(acts).union(*map(clips_of, others.values()))
        for ao in aos:
            if ao not in rigs:
                clips, amd, notes = rig(ao)
                rigs[ao] = {"amd": amd, "clips": clips or {}, "notes": notes, "wanted": set()}
            rigs[ao]["wanted"] |= wanted
        # The ACT key each GrantedEffects entry of the variety asks for (its Animation row's Id, else its action class's
        # default: class_default): the server's 0x1c8 names the skill, the client plays the key's pool (PORTING-POE2.md
        # wave 45: UrchinSlingProjectile -> Snipe). A key the ACT lacks falls back through "fallbacks".
        skills = {}
        struck.update(row["GrantedEffects"] or [])
        for e in row["GrantedEffects"] or []:
            if effects[e]["Animation"] is not None:
                skills[str(e)] = animation[effects[e]["Animation"]]["Id"]
            elif (k := class_default(e)) is not None:
                skills[str(e)] = k
        asks = {str(e): k for e in row["GrantedEffects"] or [] if str(e) not in skills and (k := asked_key(e)) is not None}
        # The Emerge a type declares as a basic action (its .ot chain) and its ACT has a clip for in the default stance (else
        # the action would have none): the longest clip it can play, in ms.
        emerge = None
        if any(re.search(r'\bbasic_action\s*=\s*"Emerge"', t) for t in chain):
            plain = {}
            for act in row["ACTFiles"] or []:
                for k, e in act_keys(act).items():
                    plain.setdefault(k, e)
            if "Emerge" in plain:
                names = {p["clip"] for e in (plain["Emerge"], acts.get("Emerge") or {}) for p in e.get("pool", [])}
                lengths = [c["length"] for ao in aos for n in names if (c := rigs[ao]["clips"].get(n))]
                emerge = max(lengths, default=0) or None
        out["varieties"][vid] = {
            "aos": aos,
            **({"emergeMs": emerge} if emerge else {}),
            **({"stance": stance} if stance else {}),
            **({"stanceNumber": number} if (number := stance_number(row["ACTFiles"] or [], stance)) else {}),
            **({"stances": stances} if (stances := act_stance_keys(row["ACTFiles"] or [])) else {}),
            "skills": skills,
            **({"asks": asks} if asks else {}),
            "slowToIdle": ot_bool(chain, "Actor", "slow_animations_go_to_idle"),
            "usesAnimationLength": ot_stat(chain, "action_attack_or_cast_time_uses_animation_length") == 1,
            **({"actMovementSpeed": act_speed} if act_speed is not None else {}),
            "acts": acts,
            **({"stanceActs": others} if others else {}),
        }
        print(f"{vid}: {len(acts)} keys, {len(aos)} ao", file=sys.stderr)
    for ao, r in rigs.items():
        keep = {k: v for k, v in r["clips"].items() if k in r["wanted"]}
        missing = sorted(r["wanted"] - set(r["clips"]))
        out["rigs"][ao] = {"amd": r["amd"], "clips": keep, **({"missing": missing} if missing else {}),
                           **({"notes": r["notes"]} if r["notes"] else {})}
    # Coverage of the melee key.
    melee_total = melee_pattern = melee_contact = 0
    for vid, v in out["varieties"].items():
        pool = (v["acts"].get("Melee") or {}).get("pool") or []
        if not pool:
            continue
        melee_total += 1
        ok_p = ok_c = True
        for ao in v["aos"]:
            clips = out["rigs"].get(ao, {}).get("clips", {})
            for e in pool:
                c = clips.get(e["clip"]) or {}
                ok_p &= any(p.get("shape") == "Circle" and p.get("direction") in ("Left", "Right") for p in c.get("patterns", []))
                ok_c &= bool((c.get("events") or {}).get("contact"))
        melee_pattern += ok_p
        melee_contact += ok_c
    out["strikeShares"] = strike_shares(effects, struck)
    out["tableCharges"] = table_charges()
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as f:
        json.dump(out, f, separators=(",", ":"))
    clips = sum(len(r["clips"]) for r in out["rigs"].values())
    print(f"{len(out['varieties'])} varieties, {len(out['rigs'])} rigs, {clips} clips -> {OUT}", file=sys.stderr)
    print(f"Melee: {melee_total} varieties; every clip a Circle Left/Right sweep: {melee_pattern}; every clip a contact "
          f"event: {melee_contact}", file=sys.stderr)


if __name__ == "__main__":
    main()
