"""Writes Agents/docs/poe2-passive-stats.md: every stat of the PoE2 passive tree's nodes and what the server does with it.

    python scripts/re/poe2/passive_stat_coverage.py [--out PATH]

Inputs: data/poe2/passives.json (scripts/re/poe2/passives.py), data/poe2/passive-tree.json (passive_tree.py; only the
nodes of the tree's graph count), the client's English stat descriptions (stat_descriptions.py) and the server's source.

The marks of a stat:
- "server": tests/GameServer.Core.Tests/Data/player-stat-cases.tsv has a case for it. The Core suite measures every case
  (PlayerStatCasesPoe2Tests): the stat changes what its text says by the amount the text says, and nothing while its
  condition does not hold;
  or a line of tests/GameServer.Core.Tests/Data/passive-stat-marks*.tsv (stat, server, Class.Method; as item-stat-marks.tsv)
  names the test that measures it, for what the cases' bench has no scene for;
- "client": seen or traced in the real client (CLIENT below, with where it is written down);
- "display": text only (display_* / *_display, and the attribute node's display_passive_attribute_text), or drawn by the client alone (DRAWN);
- "open": none of these. The reason says whether a consumer in the server's source names the stat (CONSUMERS; an
  interpolated C# string such as $"base_{name}_damage_resistance_%" matches any word in its holes), which proves nothing
  about what it does, or nothing reads it.
Only the stats of small and notable nodes are listed; the keystones and the ascendancies have their own ledger
(keystone_ledger.py, poe2-keystones-ascendancies.md). The node counts are of all the tree's nodes. Rerun after a change of the
cases, the consumers or the data.
"""
import argparse
import collections
import glob
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import stat_descriptions  # noqa: E402

CORE = os.path.join(REPO, "src", "GameServer.Core")
CASES = os.path.join(REPO, "tests", "GameServer.Core.Tests", "Data", "player-stat-cases.tsv")
# stat -> where its sight in the real client is written down.
CLIENT = {}
# Where a stat's name says something about the server: all of the source but the tables that list every name of the client's.
TABLES = {"Poe2SkillStatKeys.cs", "Poe2SkillStatKeys100.cs", "Poe2StatCalculatorTable.cs", "Poe2StatCalculatorTable100.cs"}
CONSUMERS = sorted(os.path.relpath(p, CORE).replace(os.sep, "/") for p in glob.glob(os.path.join(CORE, "**", "*.cs"), recursive=True)
                   if os.path.basename(p) not in TABLES and os.sep + "obj" + os.sep not in p and os.sep + "bin" + os.sep not in p)
# SkillStats (Poe2PassiveStats) hands these to SupportsPoe2.ApplyStat under their own name.
NOTES = {
    "base_cooldown_speed_+%": "cooldown recovery (wave 83, SkillCooldownPoe2)",
}

# Why a stat is open, first match of the name: one stat's own reason, then the mechanics the server does not have (checked in the
# source 2025-12-25; take a line out when the mechanic is built).
REASONS = [(re.compile(rx), why) for rx, why in [
    (r"^base_slow_potency_\+%$", "the client applies it to its own movement (-30 % at -50 % is -15 %); to be seen in the real client"),
    (r"^flask_duration_\+%$", "no calculator of the client reads its virtual stat: what it changes is not known"),
    (r"^skill_effect_duration_\+%_when_using_shapeshift_skills$", "the client's calculator gives 200 for 100, against the text; not explained"),
    (r"^(minion_resummon_speed_\+%|minion_chaos_resistance_%|minion_elemental_resistance_%|reservation_efficiency_\+%_of_meta_skills)$",
        "built, no case yet: the bench has no scene for it"),
    (r"^minion_critical_strike_multiplier_\+$", "built with the minions' critical hits, no case yet"),
    (r"^base_stun_recovery_\+%$", "no calculator but the block recovery's reads its sum: what it changes on the server is not known"),
    (r"enemies_you_blind", "a further effect of the player's Blind that is not built"),
    (r"rearm_surpassing|additional_fissure|fissures_to_branch", "built on other branches (fix/item-stats, fix/supports-batch-b), not merged here yet"),
    (r"^spell_skills_fire_2_additional_projectiles", "built; the bench cannot count the projectiles of a spell's volley"),
    (r"^companions_in_presence_have_onslaught", "waits for companions"),
    (r"^parry_area_of_effect", "the server's Parry strikes the one monster whose blow it met: it has no area"),
    (r"^active_block_maximum_distance", "the dash of a parry to a monster farther off is not ported"),
    (r"^movement_speed_penalty_\+%_while_performing_ready_stance$", "no calculator of the client reads it: how it joins the skill's penalty is not known"),
    (r"^chance_to_fork_extra_projectile_%$", "the client rolls it itself (its sum 0x142826750) and the seed of its roll is not read yet"),
    (r"^regenerate_%_life_over_1_second_when_stunned$", "read, but no stun of the bench's player showed it"),
    (r"shapeshift|reverted|wolf|bear_|wyvern", "a rule of the animal forms that is not built or not measured"),
    (r"shade", "the server has no Shades"),
    (r"(^|_)ward(_|$)", "the server has no Runic Ward yet (in work)"),
    (r"companion", "waits for companions"),
    (r"^chance_%_to_gain_archon_of_undeath_on_using_command_skill$", "built (ArchonOnCommand); the server has no use of a Command skill yet that calls it"),
    (r"archon", "Archon is there; this effect of it is not built or has no case"),
    (r"^enemies_from_which_you_extract_impale_life_regen", "the server's monsters regenerate no life"),
    (r"parry|parried", "Parry is there; this effect of it is not built"),
    (r"impale", "Impale is there; this effect of it is not built"),
    (r"combo", "Combo is there; this effect of it is not built"),
    (r"fissure$|additional_fissure", "only Earthrend's one fissure is there: no more and no branches of it"),
    (r"puppet", "the server has no Puppet Master"),
    (r"heat_is", "Heat is there; no case yet"),
    (r"ancestral", "the boost is there; this effect of it is not built"),
    (r"blade_pillar|buried_blade", "Buried Blades are there; this effect of them is not built"),
    (r"sand_disk", "the server has no Sand Disks"),
    (r"aftershock", "this source of an Aftershock is not built"),
    (r"convergence", "the server has no Convergence"),
    (r"coating", "the server has no Coatings"),
    (r"invocation|invoked|invocated", "Invocations are there; this effect of them is not built"),
    (r"ballista", "ballistas are not told from other totems"),
    (r"readied|ready_stance", "Ready Stance is there; this effect of it is not built"),
    (r"ambushing", "the server does not know Ambushing skills"),
]]

STRING = re.compile(r'(\$?)"([^"\n]*)"')


def consumer_patterns():
    exact, patterns, where = set(), [], collections.defaultdict(set)
    for rel in CONSUMERS:
        path = os.path.join(CORE, *rel.split("/"))
        if not os.path.exists(path):
            continue
        name = os.path.basename(path)
        source = open(path, encoding="utf-8", errors="replace").read()
        for m in STRING.finditer(source):
            text = m.group(2)
            if not re.fullmatch(r"[A-Za-z0-9_+%{}()\-.\s:]+", text) or "_" not in text:
                continue
            if m.group(1) == "$" and "{" in text:
                # Poe2HitStats' keys of its own table (minimum_{type}) are no stats, nor is a name of holes alone.
                if source.endswith("Layouts[", 0, m.start()) or not re.search("[a-z]", re.sub(r"\{[^}]*\}", "", text)):
                    continue
                rx = re.escape(text)
                # A hole is one word (a damage or charge type), or SkillChargesPoe2's Word(type) "<type>_charge".
                rx = re.sub(r"\\\{[^}]*\\\}", "(?:(?:endurance|frenzy|power)_charge|[a-z]+)", rx)
                patterns.append((re.compile("^" + rx + "$"), name))
            else:
                exact.add(text)
                where[text].add(name)
    return exact, patterns, where


def cases():
    found = collections.defaultdict(list)
    for line in open(CASES, encoding="utf-8"):
        if line.strip() and not line.startswith("#"):
            stat, value, probe, scene, without, amount = line.rstrip("\r\n").split("\t")
            found[stat].append((probe, scene, without, amount))
    return found


# Stats that change only what the client draws, with its reader (build 27491293).
DRAWN = {
    "can_see_monster_categories": "the panel over a monster gets its variety's category row with it, none without (0x14048080a)",
}


def marks():
    """stat -> the tests that passive-stat-marks*.tsv names. Stops at a test that is not there."""
    found, tests = collections.defaultdict(list), {}
    for path in glob.glob(os.path.join(REPO, "tests", "GameServer.Core.Tests", "*.cs")):
        tests[os.path.basename(path)[:-3]] = open(path, encoding="utf-8", errors="replace").read()
    for path in sorted(glob.glob(os.path.join(os.path.dirname(CASES), "passive-stat-marks*.tsv"))):
        for line in open(path, encoding="utf-8"):
            if not line.strip() or line.startswith("#"):
                continue
            stat, mark, proof = line.rstrip("\r\n").split("\t")
            name, _, method = proof.partition(".")
            if mark != "server" or not re.search(rf"\bvoid {re.escape(method)}\(", tests.get(name, "")):
                sys.exit(f"{os.path.basename(path)}: there is no test {proof}")
            found[stat].append(proof)
    return found


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=os.path.join(REPO, "Agents", "docs", "poe2-passive-stats.md"))
    args = ap.parse_args()
    nodes = json.load(open(os.path.join(REPO, "data", "poe2", "passives.json"), encoding="utf-8"))
    tree = json.load(open(os.path.join(REPO, "data", "poe2", "passive-tree.json"), encoding="utf-8"))
    ids = {int(k) for k in tree["nodes"]}
    disabled = {a["row"] for a in tree["ascendancies"] if a.get("disabled") or a["name"].startswith("[DNT")}
    inn = [e for e in nodes if e["graphId"] in ids and e.get("ascendancyRow") not in disabled]
    exact, patterns, where = consumer_patterns()
    desc = stat_descriptions.descriptions()

    count = collections.Counter()
    kinds = collections.defaultdict(set)
    for e in inn:
        kind = ("ascendancy" if "ascendancyRow" in e else "keystone" if e.get("keystone")
                else "notable" if e.get("notable") else "small")
        for s in e["stats"]:
            count[s[0]] += 1
            kinds[s[0]].add(kind)

    def status(stat):
        if stat.startswith("display_") or stat.endswith("_display") or "_display_" in stat:
            return "display", ""
        if stat in exact:
            return "read", ", ".join(sorted(where[stat]))
        for rx, name in patterns:
            if rx.match(stat):
                return "read", name
        if stat.startswith("display_") or stat.endswith("_display") or "_display_" in stat:
            return "display", ""
        return "open", ""

    measured, marked = cases(), marks()
    unknown = sorted((set(measured) | set(marked)) - set(count))
    if unknown:
        print("cases of stats on no node:", ", ".join(unknown), file=sys.stderr)

    def mark(stat):
        st, src = status(stat)
        if stat in measured:
            what = "; ".join(sorted({probe + ("" if scene == "plain" and without == "-" else f" ({scene})") for probe, scene, without, _ in measured[stat]}))
            return "server", what
        if stat in marked:
            return "server", "; ".join(marked[stat])
        if st == "display" or stat in DRAWN:
            return "display", DRAWN.get(stat, "")
        for rx, why in REASONS:
            if rx.search(stat):
                return "open", why
        return "open", f"named in {src}, not measured" if st == "read" else "nothing reads it"

    rows = []
    for stat, n in count.most_common():
        st, src = mark(stat)
        text = stat_descriptions.english(stat, desc).replace("|", "/")
        if len(text) > 110:
            text = text[:107] + "..."
        rows.append((stat, n, "/".join(sorted(kinds[stat])), st, CLIENT.get(stat, ""), src, text))
    by = collections.Counter(r[3] for r in rows)
    nodes_by = collections.Counter()
    for r in rows:
        nodes_by[r[3]] += r[1]

    out = []
    w = out.append
    w("# PoE2 passive tree: every node stat and the server (generated)")
    w("")
    w("Generated by `python scripts/re/poe2/passive_stat_coverage.py` from `data/poe2/passives.json`, "
      "`data/poe2/passive-tree.json`, the client's English stat descriptions (`passive_skill_stat_descriptions.csd`, "
      "`stat_descriptions.csd`) and the server's source. Do not edit by hand; the explanations are in "
      "[poe2-passive-tree.md](poe2-passive-tree.md).")
    w("")
    w("**server**: a case of `tests/GameServer.Core.Tests/Data/player-stat-cases.tsv` or the test named measures it, and the Core suite fails when "
      "the amount is not the one its text says. **client**: seen or traced in the real client. **display**: text only, or drawn by the client alone (its reader is named). **open**: "
      "neither, with the reason; a name in the source is not a proof. Only small and notable nodes' stats are listed: the keystones and "
      "ascendancies are in `poe2-keystones-ascendancies.md` (`scripts/re/poe2/keystone_ledger.py`).")
    w("")
    own = [r for r in rows if set(r[2].split("/")) & {"small", "notable"}]
    w("| Mark | Stats on small and notable nodes | Stats, all nodes | Node-stat entries, all nodes |")
    w("|---|---|---|---|")
    for st in ("server", "display", "open"):
        w(f"| {st} | {sum(r[3] == st for r in own)} | {by[st]} | {nodes_by[st]} |")
    w(f"| client | {sum(bool(r[4]) for r in own)} | {sum(bool(r[4]) for r in rows)} | {sum(r[1] for r in rows if r[4])} |")
    w(f"| all | {len(own)} | {len(rows)} | {sum(nodes_by.values())} |")
    w("")
    # A node counts as proven when a case measures every stat of it that is not text only.
    told = {r[0]: (r[3], r[5]) for r in rows}
    preset = {n["id"] for n in json.load(open(os.path.join(REPO, "tests", "GameServer.Core.Tests", "Data", "Presets", "lightning-deadeye.json"), encoding="utf-8"))["nodes"]}
    plain = [e for e in inn if "ascendancyRow" not in e and not e.get("keystone") and not e.get("attribute") and e["stats"]]

    def tally(some):
        whole = part = none = 0
        reasons = collections.Counter()
        for e in some:
            stats = [s[0] for s in e["stats"] if told[s[0]][0] != "display"]
            left = [s for s in stats if told[s][0] != "server"]
            whole, part, none = whole + (not left), part + (0 < len(left) < len(stats)), none + (0 < len(left) == len(stats))
            if left:
                said = {told[s][1] for s in left}
                reasons["a mechanic is missing or its rule is not known" if any(r != "nothing reads it" and "not measured" not in r and "no case" not in r for r in said)
                        else "no code reads a stat of it" if "nothing reads it" in said else "built or named in the source, but no case yet"] += 1
        return len(some), whole, part, none, reasons

    w("| Small and notable nodes (without the attribute nodes) | Nodes | Every stat measured | Some | None |")
    w("|---|---|---|---|---|")
    counted = [("the tree", tally(plain)), ("the Lightning Arrow Deadeye's own", tally([e for e in plain if e["graphId"] in preset]))]
    for name, (n, whole, part, none, _) in counted:
        w(f"| {name} | {n} | {whole} | {part} | {none} |")
    w("")
    for name, (*_, reasons) in counted:
        w(f"Open nodes, {name}: " + "; ".join(f"{n} {why}" for why, n in reasons.most_common()) + ".")
    w("")
    w("## Every stat")
    w("")
    w("| Stat | Nodes | Kinds | Mark | Client | Measured, or the reason | Client description |")
    w("|---|---|---|---|---|---|---|")
    for stat, n, kind, st, seen, src, text in own:
        w(f"| `{stat}` | {n} | {kind} | {st} | {seen} | {src} | {text} |")
    os.makedirs(os.path.dirname(args.out), exist_ok=True)
    with open(args.out, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(out) + "\n")
    print(f"{len(rows)} stats: {dict(by)}; node entries {dict(nodes_by)} -> {args.out}", file=sys.stderr)


if __name__ == "__main__":
    main()
