"""What a player skill's action class reads from the skill's record and the record lacks (client build 27491293).

    python scripts/re/poe2/action_stat_reads.py <survey.json> [effect id ...]     (POE2_EXE, POE2_BUNDLES)
    python scripts/re/poe2/action_stat_reads.py --table     writes src/GameServer.Core/World/Poe2ActionStatReads100.cs

For each gem of the survey (SkillSurveyPoe2Tests' file, whose "record" lists the keys the client is sent): the methods of its
action's vtable that at most SHARED classes have, their constructors and the helpers only they call (DEPTH deep), and every stat id those
pass to a call. Listed is a stat the record lacks and the gem has something for: the stat itself, or an input of its
calculator (a final such as skill_detonation_time, which the client does not work out from the record: without it Frost Bomb
ended the client). A list of places to look at: a stat behind a condition is in it too.
"""
import collections
import functools
import json
import os
import re
import struct
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import dat  # noqa: E402
import pe2  # noqa: E402
from pe2 import BASE, disasm, func_bounds, read  # noqa: E402

REGISTER, SHARED, DEPTH = 0x141c25dc0, 6, 3
# How often a skill empowers others and for how long (0x1415f93b0, 0x1415f9370), methods 16 classes share. A count of 0 ends
# the client's empowerment as it is made (0x141c17720), and Echoing Strikes' (0x141cab309) and Barrage's (0x1416e2729) read on
# through its missing part: the client ends.
EMPOWER = {0x1415f93b0, 0x1415f9370}
DEPLOYED_LIMIT = "0x141c14e90"   # (action, limit stat over the stack, ...): ends the oldest deployed objects past the limit
ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..")
stats = dat.table("Stats")
names = [r["Id"] for r in stats]
text, start = bytes(pe2._text), BASE + pe2._tv
code = lambda a: start <= a < start + len(text)  # noqa: E731
_ins, KEPT = {}, 4000   # functions held; a capstone instruction with its details takes some 3 KB, all of them took 8 GB
Ins = collections.namedtuple("Ins", "address size mnemonic op_str")
_plain = pe2.capstone.Cs(pe2.capstone.CS_ARCH_X86, pe2.capstone.CS_MODE_64)


def lines_of(lo, hi):
    return [Ins(at, size, sys.intern(m), sys.intern(o)) for at, size, m, o in _plain.disasm_lite(read(lo, hi - lo), lo)]


def ins(a):
    """The instructions of the function at a: address, size, mnemonic and op_str, no operands."""
    if a not in _ins:
        fb = func_bounds(a)
        got = lines_of(*fb) if fb and fb[1] - fb[0] < 0x8000 else []
        while fb and got and got[-1].mnemonic not in ("ret", "jmp", "int3"):   # a function in several .pdata parts
            nx = func_bounds(fb[1])
            if not nx or nx[0] != fb[1] or len(got) > 6000:
                break
            fb = nx
            got = got + lines_of(*fb)
        while len(_ins) >= KEPT:
            del _ins[next(iter(_ins))]
        _ins[a] = got
    return _ins[a]


def rip(x):
    m = re.search(r"\[rip ([+-]) (0x[0-9a-f]+)\]", x.op_str)
    return m and x.address + x.size + (1 if m[1] == "+" else -1) * int(m[2], 16)


def cstr(a):
    b = read(a, 64).split(b"\0")[0]
    return b.decode("ascii") if b and all(32 < c < 127 for c in b) else None


def is_action(v):
    """An action's own table has over 150 methods; those of its other bases (ThrowTrap's at +0xa8) are short."""
    try:
        return len(slots(v)) > 150
    except ValueError:
        return False


def registry():
    """{action name: (constructor, vtable, methods of its other bases)}. Those (Volcano's at +0x7b0) stand right before another table, often
    the action's own, so each ends where the next known one begins."""
    arr = np.frombuffer(text, dtype=np.uint8)
    at = np.nonzero(arr[:-5] == 0xE8)[0]
    rel = sum(arr[at + 1 + i].astype(np.int64) << (8 * i) for i in range(4))
    rel = np.where(rel >= 1 << 31, rel - (1 << 32), rel)
    out = {}
    for site in (start + at[start + at + 5 + rel == REGISTER]).tolist():
        fb = func_bounds(site)
        name, factories = None, []
        for x in disasm(*fb) if fb else []:
            if x.mnemonic == "lea" and rip(x):
                if x.op_str.startswith("rcx"):
                    name = cstr(rip(x))
                elif code(rip(x)):
                    factories.append(rip(x))
            if x.address == site and name and factories:
                out[name] = factories[-1]
    bases = {}   # constructor: the tables of the object's other bases

    def vtable(f):
        # The table stored at the object's own start; one at an offset is another base's (ChannelledSlam's at +0xa8, right after its own).
        held, found = {}, None
        for x in ins(f):
            m = re.match(r"(r\w+), ", x.op_str)
            if x.mnemonic == "lea" and rip(x):
                held[m[1]] = rip(x)
            elif x.mnemonic == "mov" and (s := re.match(r"qword ptr \[r\w+\], (r\w+)$", x.op_str)):
                if (v := held.get(s[1])) and is_action(v):
                    found = v
            elif x.mnemonic == "mov" and (s := re.match(r"qword ptr \[r\w+ \+ 0x[0-9a-f]+\], (r\w+)$", x.op_str)):
                if v := held.get(s[1]):
                    bases.setdefault(f, set()).add(v)
            elif x.mnemonic == "call":
                for r in ("rax", "rcx", "rdx", "r8", "r9", "r10", "r11"):
                    held.pop(r, None)
            elif m and x.mnemonic != "cmp" and x.mnemonic != "test":
                held.pop(m[1], None)
        return found
    vt = {}
    for name, f in out.items():
        # Volcano's factory calls the constructor (the last call before its return) instead of holding it.
        for at in [f, *calls(f)[:0:-1]]:
            if v := vtable(at):
                vt[name] = (at, v)
                break
    known = sorted({v for _, v in vt.values()} | {b for of in bases.values() for b in of})
    ends = dict(zip(known, known[1:]))
    return {n: (at, v, [f for b in sorted(bases.get(at, ())) for f in slots(b, min(330, (ends.get(b, b + 8) - b) // 8))]) for n, (at, v) in vt.items()}


def slots(v, n=330):
    out = []
    for q in struct.unpack(f"<{n}Q", read(v, 8 * n)):
        if not code(q):
            break
        out.append(q)
    return out


def calls(a):
    return [int(x.op_str, 16) for x in ins(a) if x.mnemonic in ("call", "jmp") and re.match(r"0x[0-9a-f]+$", x.op_str) and code(int(x.op_str, 16))]


def reads(a):
    out, list_ = set(), ins(a)
    for k, x in enumerate(list_):
        m = re.match(r"(?:edx|r8d|r9d), (0x[0-9a-f]+)$", x.op_str) if x.mnemonic == "mov" else None
        if m and 0x40 < int(m[1], 16) <= len(names) and any(y.mnemonic == "call" or y.mnemonic == "jmp" and re.match(r"r\w+$", y.op_str) for y in list_[k + 1:k + 9]):
            out.add(int(m[1], 16))
        m = re.match(r"[dq]word ptr \[r[sb]p [+-] 0x[0-9a-f]+\], (0x[0-9a-f]+)$", x.op_str) if x.mnemonic == "mov" else None
        if m and 0x40 < int(m[1], 16) <= len(names) and next((y.op_str for y in list_[k + 1:k + 12] if y.mnemonic == "call"), "") == DEPLOYED_LIMIT:
            out.add(int(m[1], 16))
    return out


_calc = {}


def inputs(key):
    """The stats a calculator reads (none: the stat has no calculator)."""
    if key in _calc:
        return _calc[key]
    _calc[key] = set()
    p, at = b"\xba" + key.to_bytes(4, "little"), -1
    while (at := text.find(p, at + 1)) >= 0 and start + at < 0x140130000:
        for x in ins(start + at):
            if x.mnemonic == "lea" and x.op_str.startswith("r8,") and rip(x) and code(rip(x)):
                _calc[key] = reads(rip(x)) - {key}
                return _calc[key]
    return _calc[key]


# The finals the server works out for a record (Poe2SkillRecordStats.ActionStats), by the base stat a gem has.
FINALS = {"virtual_base_number_of_empowers_given_by_this_skill": "skill_empowers_other_skills",
          "active_skill_area_of_effect_radius": "active_skill_base_area_of_effect_radius",
          "active_skill_secondary_area_of_effect_radius": "active_skill_base_secondary_area_of_effect_radius",
          "active_skill_tertiary_area_of_effect_radius": "active_skill_base_tertiary_area_of_effect_radius",
          "skill_effect_duration": "base_skill_effect_duration", "virtual_wall_maximum_length": "wall_maximum_length",
          "skill_detonation_time": "base_skill_detonation_time",
          "secondary_skill_effect_duration": "base_secondary_skill_effect_duration",
          "virtual_flameblast_maximum_stages": "flameblast_maximum_stages",
          "virtual_incinerate_maximum_stages": "incinerate_maximum_stages",
          "virtual_sandstorm_swipe_max_stages": "sandstorm_swipe_max_stages",
          "virtual_channelled_slam_max_stages": "channelled_slam_max_stages",
          "virtual_detonating_arrow_max_number_of_stages": "detonating_arrow_max_number_of_stages",
          "virtual_sandstorm_waltz_max_stages": "sandstorm_waltz_max_stages",
          "virtual_number_of_tornados_allowed": "number_of_tornados_allowed",
          "virtual_spike_slam_max_spikes": "spike_slam_max_spikes",
          "virtual_firestorm_max_number_of_storms": "firestorm_max_number_of_storms",
          "virtual_icestorm_max_number_of_storms": "icestorm_max_number_of_storms",
          "living_bomb_number_of_bombs_allowed": "living_bomb_base_number_of_bombs_allowed",
          "number_of_ice_volcanos_allowed": "base_number_of_ice_volcanos_allowed",
          "volcanic_fissure_maximum_number_of_fissures": "volcanic_fissure_base_maximum_number_of_fissures",
          "fury_of_the_mountain_maximum_number_of_fissures": "fury_of_the_mountain_base_maximum_number_of_fissures",
          "forge_hammer_maximum_number_of_fissures": "forge_hammer_base_maximum_number_of_fissures",
          "virtual_ritual_of_power_maximum_number_of_rituals": "ritual_of_power_maximum_number_of_rituals",
          "virtual_lightning_storm_max_number_of_storms": "lightning_storm_max_number_of_storms",
          "virtual_batstorm_maximum_number_of_storms_allowed": "batstorm_maximum_number_of_storms_allowed",
          "number_of_entangle_roots_allowed": "base_number_of_entangle_roots_allowed",
          "number_of_awakened_forests_allowed": "base_number_of_awakened_forests_allowed",
          "volcano_number_of_geysers_allowed": "volcano_base_number_of_geysers_allowed",
          "number_of_totems_allowed": "base_number_of_totems_allowed", "totem_range": "base_totem_range",
          "skill_summons_totems": "base_number_of_totems_allowed",
          "cascade_attack_total_distance": "cascade_attack_base_total_distance",
          "virtual_main_hand_melee_dash_range": "base_melee_dash_range",
          "virtual_off_hand_melee_dash_range": "base_melee_dash_range",
          "virtual_projectiles_cannot_chain": "base_projectiles_cannot_chain",
          "virtual_projectiles_cannot_fork": "projectiles_cannot_fork", "skill_can_ambush": "base_skill_can_ambush"}

# Left out until the server throws a crossbow barrage one after the other and spends a cooldown use for each, as the client does with them
# (0x141cf2dc0, 0x141cfc820): the client would show another picture than the hits.
NOT_YET = {"projectiles_crossbow_barrage", "crossbow_barrage_attack_time_ratio_%", "crossbow_barrage_uses_manual_cooldown_each_time"}


# The classes whose other bases' methods count too: Volcano reads its slams there. The rest read some forty more stats in theirs (Storm Lance's
# flight, the crossbows' ammunition, Conductive Runes' times): left out until each is held against what the server does.
WITH_BASES = {"Volcano", "WolfLunarBlessing", "MantraOfIllusions", "FalseLife", "SandstormWaltz"}


# What a class calls through a function object, which the calls do not show: Winter Fusillade's shot (0x141f3d610 holds it), which counts its stages.
BY_OBJECT = {"ShardOfWinter": {0x141f3cde0}}

# Limits held in a register, by the skill's variation: Firestorm's and Icestorm's (0x141e1b055).
LIMITS_OF = {"FirestormPlayer": {0x47f5, 0x5f04}}
FISSURE_LIMIT = 0x930 // 8   # the method by which a fissure's class names the limit it hands to DEPLOYED_LIMIT (0x141fe7891)


def fissure_limit(table):
    """The limit a class of the volcanic fissures' family names, for the method only returns it."""
    m = len(table) > FISSURE_LIMIT and re.match(rb"\xb8(....)\xc3", read(table[FISSURE_LIMIT], 6), re.S)
    k = struct.unpack("<I", m[1])[0] if m else 0
    return {k} if 0 < k <= len(names) and names[k - 1].endswith("fissures") else set()


def stage_reads(f, deep=2, memo={}):
    """The stats of stages a method reads, itself or in what it calls, whoever else calls that: the clip's gain_stage event is handled far down
    (Detonating Arrow's 0x14166add0), and a skill whose record lacks its most stages has none in the client and never ends, or ends at once."""
    if (f, deep) not in memo:
        memo[f, deep] = set()
        memo[f, deep] = {k for k in reads(f) if "stage" in names[k - 1]}.union(*[stage_reads(c, deep - 1) for c in calls(f)] if deep else [])
    return memo[f, deep]


def table(gems, seen, shared, action):
    """Poe2ActionStatReads100.cs: per gem effect the stats of its main set, and the finals of them, that its action reads: in
    methods of its own (seen), and in those more than SHARED classes have (shared)."""
    used, lines, wide = {}, [], []
    for g in sorted((g for g in gems.values() if g["kind"] != "support" and g.get("effect")), key=lambda g: g["effect"]["id"]):
        e = g["effect"]
        main = (e.get("sets") or [None])[0]
        if not main or any(line.startswith(f'            ["{e["id"]}"]') for line in lines + wide):
            continue
        has = {*main["flags"], *main["stats"]} | {k for lv in g["levels"] for s in lv[3].get("sets", []) if s["set"] == 0 for k in s["stats"]}
        if "EmpowersOtherSkill" in e["types"]:   # ActiveSkillType's FlagStat, which no stat set names
            has.add("skill_empowers_other_skills")
        of = lambda keys: {names[k - 1] for k in keys.get(action.get(e["action"]), ()) if names[k - 1] in has or FINALS.get(names[k - 1]) in has} - NOT_YET
        own = of(seen)
        for got, to in ((sorted(own), lines), (sorted(of(shared) - own), wide)):
            if not got:
                continue
            used.update({n: names.index(n) + 1 for n in got})
            to.append(f'            ["{e["id"]}"] = [{", ".join(chr(34) + n + chr(34) for n in got)}],')
    out = os.path.join(ROOT, "src/GameServer.Core/World/Poe2ActionStatReads100.cs")
    with open(out, "w", encoding="utf-8", newline="\n") as f:
        f.write("namespace GameServer.Core.World;\n\n/// <summary>Generated by scripts/re/poe2/action_stat_reads.py --table from the client of build 27491293, the keys are\n"
                "/// 27643583's; do not edit.\n"
                "/// Per skill the stats of its main set, and the finals made of them, that its action class reads from the skill's record.</summary>\n"
                "public static class Poe2ActionStatReads100\n{\n    public static readonly IReadOnlyDictionary<string, uint> Keys = new Dictionary<string, uint>\n    {\n"
                + "".join(f'        ["{n}"] = 0x{k:x},\n' for n, k in sorted(used.items()))
                + "    };\n\n    public static readonly IReadOnlyDictionary<string, string[]> ByEffect = new Dictionary<string, string[]>\n    {\n"
                + "".join(line[4:] + "\n" for line in lines)
                + "    };\n\n    /// <summary>The same, read in methods that more than " + str(SHARED) + " action classes share.</summary>\n"
                "    public static readonly IReadOnlyDictionary<string, string[]> SharedByEffect = new Dictionary<string, string[]>\n    {\n"
                + "".join(line[4:] + "\n" for line in wide) + "    };\n}\n")
    print(f"{len(lines)} skills, {len(wide)} with shared reads, {len(used)} stats -> {out}", file=sys.stderr)


def main():
    rows = [] if sys.argv[1] == "--table" else json.load(open(sys.argv[1], encoding="utf-8"))
    data = json.load(open(os.path.join(ROOT, "data/poe2/gems.json"), encoding="utf-8-sig"))
    # A crossbow's shot is a skill of its own beside its ammunition's.
    gems = {g["id"]: g for g in data["skills"] + [t for t in data["triggered"] if "CrossbowSkill" in (t.get("effect") or {}).get("types", [])]}
    action = {r["_1"]: r["Id"] for r in dat.table("ActionTypes")}
    vt = registry()
    methods = {n: slots(v) + (more if n in WITH_BASES else []) for n, (_, v, more) in vt.items()}
    users = collections.Counter(f for t in methods.values() for f in set(t))
    own = {n: {f for f in t if users[f] <= SHARED or f in EMPOWER} | {c for c in calls(vt[n][0])[1:]} for n, t in methods.items()}
    # The helpers only they call, and those helpers' own (Glacial Cascade's 0x141ff5f80 -> 0x141ff6150 -> 0x141ff5800 places its bursts).
    parts, last = {n: set(fs) for n, fs in own.items()}, own
    for _ in range(DEPTH):
        callers = collections.defaultdict(set)
        for n, fs in last.items():
            for f in fs:
                for c in calls(f):
                    callers[c].add(n)
        last = {n: {c for f in fs for c in calls(f) if len(callers[c]) <= SHARED} - parts[n] for n, fs in last.items()}
        for n, fs in last.items():
            parts[n] |= fs
    seen = {n: set().union(*[reads(f) for f in fs], *[stage_reads(f) for f in {*methods[n], *own[n]}], *[stage_reads(f) for f in BY_OBJECT.get(n, ())],
                          LIMITS_OF.get(n, set()), fissure_limit(methods[n])) for n, fs in parts.items()}
    print(f"{len(vt)} action classes", file=sys.stderr)
    if sys.argv[1] == "--table":
        reached = functools.lru_cache(None)(lambda f: frozenset(reads(f).union(*[reads(c) for c in calls(f)])))   # a method and what it calls
        table(gems, seen, {n: set().union(*[reached(f) for f in t if users[f] > SHARED]) for n, t in methods.items()}, action)
    for r in rows:
        if len(sys.argv) > 2 and r["effect"] not in sys.argv[2:]:
            continue
        g = gems[r["id"]]
        name = action.get(g["effect"]["action"])
        has = {k for s in g["effect"].get("sets") or [] for k in [*s["flags"], *s["stats"]]} | {k for l in g["levels"] for s in l[3].get("sets", []) for k in s["stats"]}
        lacks = []
        for key in sorted(seen.get(name, ()), key=lambda k: names[k - 1]):
            if key in (r["record"] or []):
                continue
            by, todo, done = set(), [key], set()
            while todo:
                k = todo.pop()
                if k in done or len(done) > 60:
                    continue
                done.add(k)
                if names[k - 1] in has:
                    by.add(names[k - 1])
                todo += inputs(k)
            if by:
                lacks.append(f"{names[key - 1]} 0x{key:x}" + ("" if names[key - 1] in by else f" < {', '.join(sorted(by)[:3])}"))
        print(f"{r['effect']} [{name}{'' if name in vt else ' ?'}]: " + ("; ".join(lacks) or "-"))


if __name__ == "__main__":
    main()
