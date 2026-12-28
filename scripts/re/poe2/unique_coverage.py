"""Writes a table by unique: every line of its text, the stats behind it, whether the server reads them and what measures them.

    python scripts/re/poe2/unique_coverage.py [--group armour] [--out PATH] [--ref GIT_REF ...] [--level N]

--group armour writes Agents/docs/poe2-uniques-armour.md (helmets, body armours, gloves, boots). Groups: see GROUPS. --level N
writes nothing and prints what the uniques up to level N still lack, the stat most of them share first.

The marks are those of gear_stat_coverage.py (item-stat-cases*.tsv, item-stat-marks*.tsv; its head says how to add one):
a line is "server" when every stat of it is measured, "text" when it is only text, "looks" when all that is not measured are
stats that only change the item's art or effects and have no text in the game (LOOKS; the server gives the client the mod, what
it then draws is not checked), else "open". The base's own implicits count
as lines of the unique, and so do the texts uniques.py found no mod for ("unmatched"), always open. A unique is
A mod that grants or triggers a skill (mod-skills.json) needs more than its stats: the skill's own line in a granted-skill-marks*.tsv
(effect, "server", test). Without one the line is open. "withheld" is a line that is measured, whose skill the server gives to nobody
before the real client has been seen with it (ItemSkillsUnseen and ArmourAttacks in InstanceSessionPoe2.Untried.cs).
- complete: every line is server, text or looks, and the item can be made, worn, taken off and saved (WORN and SAVED below, which test
  that for every unique whose base the server can write);
- waiting: as complete, but for lines that are withheld;
- in part: some line is measured, or it has none but the base's;
- open: no line is measured.
"""
import argparse
import collections
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import gear_stat_coverage as gear  # noqa: E402

ARMOUR = {"Helmet", "Body Armour", "Gloves", "Boots"}
GROUPS = {"armour": ("unique helmets, body armours, gloves and boots", lambda t: t.get("className") in ARMOUR)}
WORN = "ItemStatCarriersPoe2Tests.Every_unique"
SAVED = "UniquesArmourPoe2Tests.Every_unique_armour_is_made_worn_taken_off_and_saved"
SOCKETS = "UniqueArmourItemsPoe2Tests.A_unique_comes_with_its_augment_sockets_and_keeps_what_was_saved"
# Components the server cannot write yet: nobody can wear such an item (Item.CanSerialize).
UNWRITABLE = set()


# Named in the client for art or effects only, with no line on the item. extra_gore and blood_price_extra_blood have a line, so they are not here.
LOOKS = {"has_gloomform_visuals", "cannon_ball_footsteps", "footstep_effect_variation", "lightning_coil_replace_damage_hit_effect_index",
         "blood_price_surge"}   # an effect on the player: MiscAnimated BloodPriceSurge; no code of the client asks for the stat


def looks(stat):
    return stat in LOOKS or stat.endswith("_art_variation")


def text_only(stat):
    return stat.startswith(("display_", "dummy_")) or "_display_" in stat or stat.endswith("_display")


def granted():
    """The effects a mod grants by its HASH16, what measures each effect, and the effects no item gives yet."""
    effects, tests, sources = collections.defaultdict(list), collections.defaultdict(list), {}
    for g in json.load(open(os.path.join(gear.REPO, "data", "poe2", "mod-skills.json"), encoding="utf-8-sig"))["mods"]:
        effects[g["hash"]].append(g["effect"])
    known = {e for by in effects.values() for e in by}
    for path, (effect, mark, proof) in gear.lines("granted-skill-marks*.tsv"):
        name, _, method = proof.partition(".")
        if name not in sources:
            sources[name] = open(os.path.join(gear.REPO, "tests", "GameServer.Core.Tests", name + ".cs"), encoding="utf-8").read()
        if effect not in known or mark != "server" or f"void {method}(" not in sources[name]:
            sys.exit(f"{path}: {effect}: no mod grants it, or there is no test {proof}")
        tests[effect].append(proof)
    core, consts, unseen = os.path.join(gear.REPO, "src", "GameServer.Core", "Protocol", "Instance"), {}, set()
    for f in os.listdir(core):
        if f.startswith("InstanceSessionPoe2") and f.endswith(".cs"):
            text = open(os.path.join(core, f), encoding="utf-8").read()
            consts.update(re.findall(r'\b(\w+Effect) = "(\w+)"', text))
            for body in re.findall(r"string\[\] (?:ItemSkillsUnseen|ArmourAttacks) = \[(.*?)\];", text, re.S):
                unseen |= {a or b for a, b in re.findall(r'"(\w+)"|(\w+)', body)}
    if not unseen:
        sys.exit("Untried.cs: ItemSkillsUnseen not found")
    return effects, tests, {consts.get(e, e) for e in unseen}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--group", default="armour", choices=sorted(GROUPS))
    ap.add_argument("--out")
    ap.add_argument("--ref", action="append", default=[])
    ap.add_argument("--level", type=int)
    args = ap.parse_args()
    title, wanted = GROUPS[args.group]
    out = args.out or os.path.join(gear.REPO, "Agents", "docs", f"poe2-uniques-{args.group}.md")
    load = lambda f: json.load(open(os.path.join(gear.REPO, "data", "poe2", f), encoding="utf-8-sig"))  # noqa: E731
    types = load("item-types.json")
    types = {t["id"]: t for t in (types if isinstance(types, list) else types["types"])}
    uniques = load("uniques.json")
    uniques = [u for u in (uniques if isinstance(uniques, list) else uniques["uniques"]) if wanted(types.get(u["base"], {}))]
    exact, patterns = gear.readers(args.ref)
    server, client, reasons = gear.confirmed(gear.carriers())

    effects, skill_tests, unseen = granted()

    def reads(stat):
        return stat in exact or any(rx.match(stat) for rx in patterns)

    def mark(stat):
        return "server" if stat in server else "text" if text_only(stat) or stat in client else "looks" if looks(stat) else "open"

    rows, blockers = [], collections.defaultdict(list)
    for u in sorted(uniques, key=lambda u: (u["level"], u["name"], u["baseName"])):
        base, mods = types[u["base"]], list(u["mods"])
        if not any(m.get("implicit") for m in mods):
            mods = [dict(m, implicit=True) for m in base.get("implicits") or []] + mods
        lines = []
        for m in mods:
            stats = [s["id"] for s in m["stats"]]
            marks = [mark(s) for s in stats]
            state = "open" if "open" in marks or not marks and m.get("text") else "looks" if "looks" in marks else "server" if "server" in marks else "text"
            proof = []
            for s, k in zip(stats, marks):
                proof += server.get(s, []) if k == "server" else reasons.get(s) or ([] if k == "text" else ["looks only, not checked in the client"] if k == "looks" else ["read, not measured" if reads(s) else "nothing reads it"])
            for e in effects.get(m.get("hash"), []):
                proof += [f"{e}: {p}" for p in skill_tests.get(e, ["the skill it grants is not measured"])]
                if e in unseen:
                    proof.append(f"{e} is withheld until the real client has shown it")
                if e not in skill_tests:
                    state = "open"
                elif state != "open" or not marks:
                    state = "withheld" if e in unseen or state == "withheld" else "server"
            text = re.sub(r"\s*\n\s*", " / ", m.get("text") or "").replace("|", "/")
            lines.append((("(base) " if m.get("implicit") else "") + (text or m["id"]), stats, all(map(reads, stats)) and bool(stats), state, "; ".join(dict.fromkeys(proof)).replace("|", "/")))
        # A line of the source's text no mod of the client carries word for word: nothing measures it as this unique's.
        for text in u.get("unmatched") or []:
            if text == f"Has {u.get('webAugmentSockets')} Augment Sockets (Hidden)":
                lines.append((text, [], True, "server", f"the number is poe2db's, not the client's; {SOCKETS}"))
                continue
            lines.append((re.sub(r"\s*\n\s*", " / ", text).replace("|", "/"), [], False, "open", "no mod of this client has this text (uniques.json, unmatched)"))
        cannot = sorted(UNWRITABLE & set(base["components"]))
        left = [x for x in lines if x[3] == "open"]
        done = [x for x in lines if x[3] in ("server", "looks", "withheld")]
        state = "in part" if cannot and done else "open" if cannot else "waiting" if not left and any(x[3] == "withheld" for x in lines) else "complete" if not left else "in part" if done else "open"
        rows.append((u, base, lines, state, cannot))
        if args.level and u["level"] <= args.level:
            for s in {s for x in left for s in x[1] if mark(s) == "open"}:
                blockers[s].append((u["level"], u["name"], len(left)))
    if args.level:
        for s, by in sorted(blockers.items(), key=lambda b: (-len(b[1]), min(b[1]))):
            print(f"{len(by)} {s}{'' if reads(s) else ' [unread]'} {'; '.join(reasons.get(s, []))[:120]}: " + ", ".join(f"{n} ({lv}, {k} open)" for lv, n, k in sorted(by)))
        return
    states = ("complete", "waiting", "in part", "open")
    count = collections.Counter(r[3] for r in rows)
    w = [f"# PoE2 {title}: which work (generated)", "",
         f"**{count['complete']} complete, {count['waiting']} waiting for the real client, {count['in part']} in part, {count['open']} open, of {len(rows)}.** Lines of text: "
         + ", ".join(f"{sum(x[3] == k for r in rows for x in r[2])} {k}" for k in ("server", "text", "looks", "withheld", "open")) + ".", "",
         f"Generated by `python scripts/re/poe2/unique_coverage.py --group {args.group}" + "".join(f" --ref {r}" for r in args.ref) + "`; do not edit by hand, its head says "
         "what counts. Complete: every line of the text, the base's implicits included, is measured on the server by the amount it "
         f"states, and the item is made, worn, taken off and saved (`{WORN}`, `{SAVED}`). \"Applied\" only says that the source names the stats, "
         "which proves nothing. The real client is not part of these marks. \"Looks\": the rest of the line is a stat without text that names art or effects "
         "only; nobody has checked what the client draws. \"Waiting\" and \"withheld\": measured in the server's tests with the switch Game_POE2_UNTRIED, but the item "
         "gives the skill to nobody before the real client has been seen with it.", "",
         "| Slot | Complete | Waiting | In part | Open | All |", "|---|---|---|---|---|---|"]
    for slot in sorted({r[1]["className"] for r in rows}):
        c = collections.Counter(r[3] for r in rows if r[1]["className"] == slot)
        w.append(f"| {slot} | " + " | ".join(str(c[s]) for s in states) + f" | {sum(c.values())} |")
    w += ["", "## Every unique, by level", "", "| Level | Unique | Base | Slot | State | Open lines |", "|---|---|---|---|---|---|"]
    for u, base, lines, state, cannot in rows:
        left = [x[0] for x in lines if x[3] == "open"] + [f"cannot be written: component {c}" for c in cannot]
        w.append(f"| {u['level']} | {u['name']} | {u['baseName']} | {base['className']} | {state} | {len(left)}: {'; '.join(left)} |" if left else f"| {u['level']} | {u['name']} | {u['baseName']} | {base['className']} | {state} | |")
    w += ["", "## Every line", "", "| Unique | Text | Stats | Applied | Mark | Measured by, or the reason |", "|---|---|---|---|---|---|"]
    for u, base, lines, state, _ in rows:
        for text, stats, applied, mk, proof in lines or [("(no text)", [], False, "text", "")]:
            w.append(f"| {u['name']} ({u['baseName']}, {u['level']}) | {text} | {', '.join(f'`{s}`' for s in stats)} | {'yes' if applied else 'no'} | {mk} | {proof} |")
    with open(out, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(w) + "\n")
    print(f"{len(rows)} uniques: {dict(count)} -> {out}")


if __name__ == "__main__":
    main()
