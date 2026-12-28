"""A boss's casts in a Gateway log that owe something the server has to send, and what was sent for each.

    python scripts/re/poe2/silent_casts.py Gateway-....log [--boss Id-or-its-end] [--object 0x10b2] [--all]

A cast (S->C 0x1c8) owes an object (0x2f7) when its skill's row in data/poe2/bosses.json has a move daemon, a spawn object of the server's or is a
summon, and a triggered action (0x1f9) when it is a geometry trigger or a beam that fires other skills. What came between this cast and the next of
the same boss counts, seven seconds at most. The boss is the unique monster the log names for the area, and its object the largest one created there
(inferred: the log ties no id to a name); --boss and --object say otherwise. Exit code 1 when a cast sent nothing. The same over all bosses without a
game: BossSilentCastsPoe2Tests. With Game_POE2_LASER_SPOTS and Game_POE2_BOSS_SHOWN_PARTS off many casts are silent by intent.
"""
import json
import os
import re
import sys

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))
FIRST_SKILL = 0x102     # ActorSkillsPoe2.FirstSkillId
PLAYER = "0x1000"
LINE = re.compile(r"^(\d\d):(\d\d):(\d\d\.\d+) \[gateway\] (\S+) => (0x[0-9a-f]+) (.*)$")
UNIQUE = re.compile(r"\[gateway\] (\S+) (\w+): (\w+) \(-?\d+, -?\d+\) unique ")


def owes(skill):
    """What the server has to send for a cast of this skill: "object", "part" or None."""
    active = skill["active"]
    if "daemon" in skill or skill.get("spawn", {}).get("serverSpawns") or active.startswith("summon_"):
        return "object"
    if "trigger" in skill or active == "trigger_beam" and skill.get("stats", {}).get("generic_skill_trigger_skills_with_id"):
        return "part"
    return None


def casts(lines, bosses, boss=None, wanted=None):
    """Yields (time, boss, skill id, owes, [what came]) for each cast of a boss."""
    named, largest, open_ = {}, {}, {}
    for text in lines:
        if u := UNIQUE.search(text):
            named[u[1]] = u[3]
            continue
        m = LINE.match(text)
        if not m:
            continue
        at, who, message, rest = int(m[1]) * 3600 + int(m[2]) * 60 + float(m[3]), m[4], m[5], m[6]
        if message == "0x1e":
            largest.pop(who, None)
            if done := open_.pop(who, None):
                yield done
        elif message == "0x2f7" and (o := re.match(r"object (0x[0-9a-f]+) \((\d+) B\)", rest)):
            if o[1] != PLAYER and int(o[2]) > largest.get(who, (0, ""))[0]:
                largest[who] = (int(o[2]), o[1])
            if who in open_ and at - open_[who][0] <= 7:
                open_[who][4].append("object")
        elif message == "0x1f9" and who in open_ and at - open_[who][0] <= 7:
            open_[who][4].append("part")
        elif message == "0x1c8" and (o := re.match(r"action (0x[0-9a-f]+) ([0-9A-F]+)", rest)):
            if o[1] != (wanted or largest.get(who, (0, None))[1]):
                continue
            name = boss or named.get(who)
            of = next((b for b in bosses if name and b["id"].rsplit("/", 1)[-1] == name.rsplit("/", 1)[-1]), None)
            index = int(o[2][-14:-6], 16) - FIRST_SKILL
            if of is None or not 0 <= index < len(of["skills"]):
                continue
            if done := open_.pop(who, None):
                yield done
            skill = of["skills"][index]
            open_[who] = (at, of["name"], skill["id"], owes(skill), [])
    yield from open_.values()


def main(argv):
    def value(name):
        return argv[argv.index(name) + 1] if name in argv else None
    with open(os.path.join(REPO, "data", "poe2", "bosses.json"), encoding="utf-8") as f:
        bosses = json.load(f)["bosses"]
    seen = silent = 0
    with open(argv[0], encoding="utf-8", errors="replace") as f:
        for at, name, skill, owed, came in casts(f, bosses, value("--boss"), value("--object")):
            seen += 1
            # (A trigger that summons has sent what it owes with the monsters.)
            bad = owed is not None and owed not in came and not (owed == "part" and "object" in came and not skill.startswith("TB"))
            silent += bad
            if bad or "--all" in argv:
                print(f"{int(at // 3600):02}:{int(at // 60 % 60):02}:{at % 60:06.3f} {name}: {skill} owes {owed or 'nothing'}, came {', '.join(sorted(set(came))) or 'nothing'}{'  <-- NOTHING' if bad else ''}")
    print(f"{seen} casts, {silent} silent")
    return 1 if silent else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
