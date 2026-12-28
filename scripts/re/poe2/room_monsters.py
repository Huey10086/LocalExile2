"""Writes data/poe2/room-monsters.json: how the monsters wait that a room places by a plain named point (a line
`x y angle "Metadata/Monsters/..."` of an .arm, with or without "force:"), or why the server leaves one out.

    python scripts/re/poe2/room_monsters.py ["<Path of Exile 2>/Bundles2"]

The names are in room_monster_names.py (the campaign's rooms; rares are monster_varieties.py's NAMED_RARES). For each one the .ot chain
it is built from (monster_varieties.load_varieties, child last) and its MonsterVarieties row say:
- {"leftOut": reason}: not in MonsterVarieties (a marker); a team of its own in Positioned (an ally or a bystander);
  built on InanimateObject or AbstractDaemon (no fighter); built on a BossBase (its fight places it); or LEFT_OUT, the few
  whose scene is not served, each with its reason there;
- a monster_emerge.py entry (`via` transitionable or state) when its script hides or freezes it until it rises;
- {"via": "pose"}: its Stance column starts it in a pose (stance2 and up: at rest, praying, a statue) and its type has the
  basic action ChangeToStance1, which ends it. With a shared state whose `create_state_<s>_0` hides a part of its mesh
  (the vases' `emerge`), `via` is "state" and that state goes to 1 with the action;
- {"via": "aggro"} as in monster_emerge.py, or {}: it stands in the open.
What wakes them is on the real server alone (the ambush objects of the rooms are server_only and have no radius): the
distance is Poe2MonsterEmerge.RiseCells, ours.
"""
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import monster_emerge as emerge  # noqa: E402  (takes the Bundles2 argument)
import dat  # noqa: E402
from room_monster_names import FIGHTERS, OTHERS  # noqa: E402

mv = emerge.mv
OUT = os.environ.get("POE2_ROOM_MONSTERS_OUT") or os.path.join(mv.REPO, "data", "poe2", "room-monsters.json")
M = "Metadata/Monsters/"

# Corpses from the start (eleven in the Hag's arena; recorded on the official server with no life).
DEAD = {"Wolves/RottenWolfDead"}

LEFT_OUT = {
    "HyenaMonster/HyenaCentaurSpearBossMinion_": "waits on the cliffs of Rathbreaker's arena for the fight",
    "BoneCultists/BoneCultist_Zealots/BoneCultistZealotSummoner_01": "the summoning ritual is not served",
    "BoneCultists/BoneCultist_Zealots/BoneCultistZealotSummoner_02": "part of a boss's arena",
    "BoneGolem/BoneGolemCultist": "the summoning ritual is not served",
}
# The same by a part of the name.
LEFT_OUT_PARTS = {
    "TreasureHunters/": "its camp places it",
    "BaronMinerPleb": "part of a boss's arena",
    "ChurchAmbush": "its ambush places it",
    "ClericSquareLandmark": "stands behind the barrier of a scene that is not served",
    "ClericRainSquareLandmark": "stands behind the barrier of a scene that is not served",
}


def left_out(variety, chain, texts):
    """Why a variety with a row is not placed, or None."""
    name = variety[len(M):]
    if name in LEFT_OUT:
        return LEFT_OUT[name]
    for part, reason in LEFT_OUT_PARTS.items():
        if part in name:
            return reason
    if any(p.endswith(("/InanimateObject", "/AbstractDaemon")) for p in chain):
        return "an object, no fighter"
    if any("/BossBase" in p for p in chain):
        return "a boss: its fight places it"
    for text in reversed(texts):
        teams = re.findall(r"(?m)^\s*team\s*=\s*(\d+)", emerge.strip_comments(text))
        if teams and teams[-1] != "0":
            return f"team {teams[-1]}: no enemy of the player"
    return None


def hidden_mesh_state(texts, shared_states):
    """The shared state at whose 0 a part of the mesh is hidden, or None."""
    for text in texts:
        client = emerge.client_block(emerge.strip_comments(text))
        for name, script in emerge.events(emerge.section(client, "StateMachine")).items():
            m = re.fullmatch(r"create_state_(\w+)_0", name)
            if m and m.group(1) in shared_states and "HideMeshSegments" in script:
                return m.group(1)
    return None


def wait_of(texts, stance, basic_actions, shared_states):
    """How a placed one waits: a monster_emerge entry, a pose, or None."""
    entry = emerge.analyse(texts, basic_actions, shared_states)
    if entry and entry["via"] != "aggro":
        return entry
    n = re.fullmatch(r"stance(\d+)", stance or "")
    if n and int(n.group(1)) > 1 and "ChangeToStance1" in basic_actions:
        state = hidden_mesh_state(texts, shared_states)
        steps = entry is not None or any("on_transition" in emerge.events(emerge.section(
            emerge.client_block(emerge.strip_comments(t)), "Transitionable")) for t in texts)
        return {"action": "ChangeToStance1", "hidden": False, "via": "state" if state else "pose", "state": state,
                "onTransition": steps}
    return entry


def main():
    table, columns = mv.varieties(), dat.table("MonsterVarieties")
    hashes = {r["Id"]: r["_1"] for r in dat.table("ActionTypes")}
    names = [M + n for n in FIGHTERS + OTHERS]
    files = mv.load_varieties([n for n in names if n in table], columns)
    out = {}
    for name in names:
        if name not in table:
            out[name] = {"leftOut": "not in MonsterVarieties: a marker"}
            continue
        row = columns[table[name][0]]
        merged = mv.ot_components.merge(name, files, {})
        texts = [mv.read_text(p + ".ot") or "" for p in merged["chain"]]
        if name[len(M):] in DEAD:
            out[name] = {"dead": True}
            continue
        reason = left_out(name, merged["chain"], texts)
        if reason:
            out[name] = {"leftOut": reason}
            continue
        entry = wait_of(texts, row["Stance"], merged["basic_actions"], [s for s, _ in merged["shared_states"]])
        if entry is None:
            out[name] = {}
        elif entry["via"] == "aggro":
            out[name] = {"via": "aggro", "onTransition": True}
        else:
            h = hashes[entry["action"]]
            clips = mv.act_clips(row, entry["action"])
            out[name] = {"action": entry["action"], "hash16": h, "skillId": h & 0x3FFF, "hidden": entry["hidden"],
                         "via": entry["via"], **({"state": entry["state"]} if entry["state"] else {}),
                         "onTransition": entry["onTransition"], "clip": clips[0] if clips else None,
                         "emergeMs": emerge.clip_end_ms(row["AOFiles"] or [], clips[0]) if clips else None}
        print(f"{name}: {out[name]}", file=sys.stderr)
    wrong = [n for n in names if ("leftOut" in out[n]) == (n[len(M):] in FIGHTERS)]
    if wrong:
        raise SystemExit("In the wrong list of room_monster_names.py: " + ", ".join(wrong))
    with open(OUT, "w", encoding="utf-8") as f:
        json.dump(out, f, indent=1)
    print(f"{len(out)} names, {sum('leftOut' in e for e in out.values())} left out -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    main()
