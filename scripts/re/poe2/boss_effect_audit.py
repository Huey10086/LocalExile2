"""What is seen of every boss attack, and what hits unseen: the table over all bosses of data/poe2/bosses.json.

    Game_POE2_BOSS_AUDIT=server.json dotnet test tests/GameServer.Core.Tests --filter BossEffectAudit
    python scripts/re/poe2/boss_effect_audit.py server.json [--all] [--json out.json]

server.json is the server half (BossEffectAuditPoe2Tests): every move played alone, the messages it sent and when it hit. This script
adds the client half from the game data and names, for each move that hits, what the client has to draw the hit with and who starts it:
- a GeometryAttack row's MiscAnimated list (row +0x04): the client creates them at the action's contact (0x141c31660), so only when
  that skill itself runs as an action (S->C 0x1c8) or as a triggered part (0x1f9);
- a projectile skill's shot, a mortar's shell: the client's action of that skill makes it;
- move_daemon and spawn_object: objects the server creates (0x2f7);
- geometry_trigger: the client draws the marker of its points only; the part its row names is the server's to send (0x1f9), and a row
  without a part leaves the choice to the server too.
A move whose own action has none of these shows its clip only.

Causes: "name" the hit's part shares no word with the move but the boss's own (the words of half his skills, or of his type): inferred
to be no hit at all; "part" the part is right and is never sent; "trigger" a trigger without a part; "object" the server's object is
missing; "unnamed" an action without damage hits and no part of the boss fits its words; "clip" the part has no art of its own, so the clip is all there is; "" seen.
"""
import collections
import json
import os
import re
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import dat  # noqa: E402
import geometry_attacks  # noqa: E402

WORD = re.compile(r"[A-Z]+(?![a-z])|[A-Z]?[a-z]+|[0-9]+")
KIND = re.compile(r"^(MAAS|CGE|EAS|EAA|EDS|EDA|MPS|MPA|MMS|SSM|SSS|DTT|CTS\d|GCS|GCA|GPA|GPS|GA|GS|GT|LG|EG|SO|MD|TB)(?=[A-Z])")
PLAIN = {"boss", "skill", "standalone", "random", "the", "map"}


def words(name):
    m = KIND.match(name)
    return [w.lower() for w in WORD.findall(name[m.end():] if m else name)]


def own_words(boss):
    """Skill id -> its words without the boss's own: those of more than half of his skills and those of his type's name."""
    skills = [s["id"] for s in boss["skills"]]
    count = collections.Counter(w for s in skills for w in set(words(s)))
    common = {w for w, c in count.items() if c > len(skills) / 2 and not w.isdigit()} | PLAIN
    common |= set(words(boss["id"].rsplit("/", 1)[-1])) | set(words(boss["id"].split("/")[2]))
    return {s: {w for w in words(s) if w not in common and not w.isdigit()} for s in skills}


def geometry_art():
    """GrantedEffects SkillID -> the MiscAnimated ids of its GeometryAttack row (+0x04: count, offset; 16 bytes a reference)."""
    rows = geometry_attacks._load()
    data = open(dat.cached(geometry_attacks.GA_PATH), "rb").read()
    var = data.find(b"\xbb" * 8, 4)
    misc = dat.table("MiscAnimated")
    art = {}
    for skill, (_, x) in rows.items():
        count, at = struct.unpack_from("<QQ", x, 4)
        art[skill] = [misc[struct.unpack_from("<Q", data, var + at + 16 * i)[0]]["Id"] for i in range(count)] if count < 50 else []
    return art


def look(skill, art):
    """What the client has for a skill beside a clip: (kind, names)."""
    active = skill["active"]
    if "geometry" in skill:
        return ("art", art.get(skill.get("skillId", 0), []))
    if "daemon" in skill:
        return ("object", [skill["daemon"]["variety"].rsplit("/", 1)[-1]])
    if "spawn" in skill:
        return ("object" if skill["spawn"].get("serverSpawns") else "client object", [o["id"] for o in skill["spawn"]["objects"]])
    if "trigger" in skill:
        t = skill["trigger"]
        return ("trigger", [t["effectId"]] if t.get("effectId") else [])
    if "projectile" in active or "mortar" in active or "glaive" in active or "spark" in active or "soulrend" in active:
        return ("shot", [skill["id"]])
    if "ground" in active or "laser" in active or "beam" in active or active in ("execute_geal", "firestorm_monster", "comet"):
        return ("effect", [active])
    return ("clip", [])


def cause(row, boss, own, art):
    """(cause, look of the skill that hits) of a move that hit the player."""
    skills = {s["id"]: s for s in boss["skills"]}
    move, part = row["Move"], row["HitEffect"] or row["Move"]
    sent = {m["Skill"] for m in row["Messages"] if m["Kind"] in ("action", "triggered")}
    made = any(m["Kind"] == "0x2f7" for m in row["Messages"])
    if made and "spawn" in skills.get(move, {}):
        return "", ("object", [])
    if part not in skills or move not in skills:
        return "", ("clip", [])
    kind, names = look(skills[part], art)
    if kind == "trigger" and not names:
        return "trigger", (kind, names)
    if kind == "object" and not made:
        return "object", (kind, names)
    if part == move and kind == "clip" and re.match("empty_action|change_to|dash_to|teleport|do_nothing", skills[move]["active"]) and sent <= {move}:
        # An action without damage or a look of its own, by a script that names no part: the part by their common words.
        found = [(len(own[move] & own[s["id"]]), s["id"]) for s in boss["skills"] if s["id"] != move and not s.get("animation")
                 and own[move] & own[s["id"]] and look(s, art)[1]]
        if not found:
            return "unnamed", (kind, names)
        return "part", look(skills[max(found)[1]], art)
    if part == move or part in sent:
        return "", (kind, names)
    if sent - {move}:
        return "", (kind, names)     # other parts were sent: the script plays the move by hand
    if not own[move] & own[part]:
        return "name", (kind, names)
    if look(skills[move], art) == ("trigger", []):
        return "trigger", (kind, names)
    return ("part" if names else "clip"), (kind, names)


def main():
    path = sys.argv[1]
    bosses = {b["id"]: b for b in json.load(open(os.path.join(REPO, "data", "poe2", "bosses.json"), encoding="utf-8"))["bosses"]}
    rows, art, out = json.load(open(path, encoding="utf-8"))["Rows"], geometry_art(), []
    own = {i: own_words(b) for i, b in bosses.items()}
    seen = set()
    for r in rows:
        key = (r["Boss"], r["Move"], r["HitEffect"])
        if not r["Move"] or key in seen:
            continue
        seen.add(key)
        why, (kind, names) = cause(r, bosses[r["Boss"]], own[r["Boss"]], art) if r["Hits"] else ("no hit", ("", []))
        out.append({"boss": r["Boss"], "name": bosses[r["Boss"]]["name"], "script": r["Script"], "move": r["Move"], "part": r["HitEffect"],
                    "shape": r["Shape"], "starts": r["Starts"], "hits": r["Hits"][:6], "kind": kind, "look": names, "cause": why,
                    "sent": sorted({m["Skill"] or m["Kind"] for m in r["Messages"]} - {"hit"})})
    if "--json" in sys.argv:
        json.dump(out, open(sys.argv[sys.argv.index("--json") + 1], "w", encoding="utf-8"), indent=1)
    hit = [o for o in out if o["hits"]]
    print(f"{len({o['boss'] for o in out})} bosses, {len(out)} moves, {sum(o['starts'] for o in out)} start, {len(hit)} hit")
    for why, n in collections.Counter(o["cause"] for o in hit).most_common():
        of = [o for o in hit if o["cause"] == why]
        print(f"{why or 'seen':8} {n:5} moves of {len({o['boss'] for o in of}):4} bosses  scripts {dict(collections.Counter(o['script'] for o in of))}"
              f"  look {dict(collections.Counter(o['kind'] for o in of))}")
    if "--all" in sys.argv:
        for o in hit:
            print("|".join([o["boss"].rsplit("/", 1)[-1], o["name"], o["move"], o["part"] or "", o["shape"], str(o["hits"][:3]), o["cause"] or "seen", o["kind"], ",".join(o["look"])]))


if __name__ == "__main__":
    main()
