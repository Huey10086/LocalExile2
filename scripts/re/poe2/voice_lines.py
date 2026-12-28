"""How long a boss's attacks speak -> data/poe2/voice-lines.json: lengths only, no sound and no text.

    python scripts/re/poe2/voice_lines.py [Bundles2 folder]

The client plays a boss's lines itself, from the events of the .ot files of its type (client build 27491293):
"on_<clip>" when the clip starts, "on_effect_start_<GrantedEffects Id>" when the action does, "on_event_<event>[_for_<clip>]"
at that event of the clip, "on_end_<clip>" at its end, each with a PlayTextAudio( NPCTextAudio Id, speaker, delay in ms ).
"varieties": for each boss of bosses.json that speaks, by "clips" and "effects" (the action's own start):
- "ms": when the longest line that can play there is over, from the start of the clip or the action, the delays included;
- "priority": NPCTextAudio's (a new line of the same speaker stops one of its own priority or a lower one: 0x1418cf470);
- "lines", "shortest", "mean", "longest": the lines the client picks from (0x1413cd710: an Id that ends in "Random" and the
  numbered ones after it, seeded with the clock of the client, in seconds) and their lengths in ms;
- "chance": percent, the event's Roll times the row's own; "cooldown": the row's MiscCooldowns, [least, most] ms.
Lines of another speaker (an NPC who comments on the fight) are left out. An event the clips do not have is in "gaps".
"""
import json
import os
import re
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import dat  # noqa: E402

REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
DATA = os.path.join(REPO, "data", "poe2")
OUT = os.path.join(DATA, "voice-lines.json")


def seconds(ogg):
    """The length of an Ogg Vorbis or Opus file: the last page's sample count over the sample rate (Opus: always 48 kHz)."""
    head, last = ogg.find(b"\x01vorbis"), ogg.rfind(b"OggS")
    if last < 0 or head < 0 and b"OpusHead" not in ogg[:200]:
        return None
    rate = struct.unpack_from("<I", ogg, head + 12)[0] if head >= 0 else 48000
    return struct.unpack_from("<q", ogg, last + 6)[0] / rate


def without_comments(text):
    return re.sub(r"/\*.*?\*/", "", re.sub(r"//[^\n]*", "", text), flags=re.S)


def closing(text, i, pair="()"):
    """The index of the bracket that closes the one before i."""
    depth = 1
    while i < len(text) and depth:
        depth += (text[i] == pair[0]) - (text[i] == pair[1])
        i += 1
    return i - 1


def handlers(text):
    """(event, body) of each event handler of an .ot, written as { ... } or as "...", comments left out."""
    text, at = without_comments(text), 0
    for m in re.finditer(r'\b(on_\w+)\s*=\s*([{"])', text):
        if m.start() < at:
            continue
        at = closing(text, m.end(), "{}") if m[2] == "{" else text.find('"', m.end())
        yield m[1], text[m.end():at]


def calls(body):
    """(NPCTextAudio Id, speaker, ms after the event, share of the times it is asked for) of a handler's lines."""
    around = [(m[1], m.end(), closing(body, m.end())) for m in re.finditer(r"\b(Delay|Roll)\s*\(", body)]
    for m in re.finditer(r"\b(?:Play|Queue)TextAudio\s*\(", body):
        args = [a.strip().strip("'\"") for a in body[m.end():closing(body, m.end())].split(",")]
        after = float(args[2]) if len(args) > 2 and re.fullmatch(r"[\d.]+", args[2]) else 0
        share = 1.0
        for name, begin, end in around:
            if not begin <= m.start() < end:
                continue
            given = re.findall(r"[\d.]+", ",".join(body[begin:end].split(",")[:2]))
            if name == "Delay" and given:
                after += float(given[0]) * 1000
            elif name == "Roll" and len(given) > 1 and float(given[1]):
                share *= min(1.0, float(given[0]) / float(given[1]))
        yield args[0], args[1] if len(args) > 1 else "", int(round(after)), share


def picks(name, rows):
    """The rows the client picks from for an Id (0x1413cd710)."""
    if name not in rows:
        return []
    found, stem = [rows[name]], name[:-6] if name.endswith("Random") else name
    n = 2
    while f"{stem}{n}" in rows:
        found.append(rows[f"{stem}{n}"])
        n += 1
    return found


def starts(event, clips):
    """[("clips" | "effects", name, ms)] an event of an .ot stands for; clips: {name: {"length", "events"}} of the variety.
    None: an event of a clip that the clips do not have."""
    if m := re.fullmatch(r"on_effect_start_(\w+)", event):
        return [("effects", m[1], 0)]
    if m := re.fullmatch(r"on_event_(\w+?)(?:_for_(\w+))?", event):
        at = [("clips", c, int(max(v["events"][m[1]]))) for c, v in clips.items() if (m[2] or c) == c and (v.get("events") or {}).get(m[1])]
        return at or None
    if (m := re.fullmatch(r"on_end_(\w+)", event)) and m[1] in clips:
        return [("clips", m[1], int(clips[m[1]]["length"]))]
    return [("clips", event[3:], 0)] if event[3:] in clips else []


def main():
    if len(sys.argv) > 1:
        dat.BUNDLES = sys.argv[1]
    import animation_clips as ac
    with open(os.path.join(DATA, "bosses.json"), encoding="utf-8") as f:
        bosses = [b["id"] for b in json.load(f)["bosses"]]
    with open(os.path.join(DATA, "animation-clips.json"), encoding="utf-8") as f:
        clip_file = json.load(f)
    rows = {r["Id"].strip(): r for r in dat.table("NPCTextAudio")}
    waits = dat.table("MiscCooldowns")
    table = {r["Id"]: r for r in dat.table("MonsterVarieties")}
    varieties = [table[b] for b in bosses if b in table]
    roots = dat.ot_roots(varieties)
    ac.prefetch({t + ".ot" for types in roots.values() for t in types}, lambda p, t: [e + ".ot" for e in ac.extends_of(t)])
    asked, gaps = {}, []
    for v in varieties:
        clips = {}
        for ao in (clip_file["varieties"].get(v["Id"]) or {}).get("aos", []):
            clips.update((clip_file["rigs"].get(ao) or {}).get("clips", {}))
        for text in ac.ot_chain(roots[v["Id"]]):
            for event, body in handlers(text):
                for name, speaker, after, share in calls(body):
                    if speaker.startswith("Metadata/NPC/"):
                        continue
                    at = starts(event, clips)
                    lines = picks(name, rows)
                    if at is None or not lines:
                        gaps.append({"variety": v["Id"], "event": event, "line": name, "reason": "no such line" if not lines else "no such event in the clips"})
                        continue
                    for kind, key, ms in at:
                        asked.setdefault(v["Id"], []).append((kind, key, ms + after, share, lines))
    sounds = {a for uses in asked.values() for use in uses for line in use[4] for a in line["AudioFiles"] or []}
    dat.fetch(sorted(sounds))
    lengths = {}
    for a in sounds:
        if os.path.exists(dat.cached(a)):
            with open(dat.cached(a), "rb") as f:
                lengths[a] = seconds(f.read())
    out = {}
    for variety, uses in asked.items():
        for kind, key, ms, share, lines in uses:
            took = [round(lengths[a] * 1000) for line in lines for a in line["AudioFiles"] or [] if lengths.get(a)]
            if not took:
                gaps.append({"variety": variety, "event": key, "line": lines[0]["Id"], "reason": "no sound"})
                continue
            cools = [[waits[c]["_1"], waits[c]["_2"]] for c in lines[0]["Cooldown"] or []]
            entry = {"line": lines[0]["Id"].strip(), "ms": ms + max(took), "priority": lines[0]["_7"], "lines": len(took), "shortest": min(took), "mean": round(sum(took) / len(took)),
                     "longest": max(took), "chance": round(share * lines[0]["_14"]), **({"cooldown": cools[0]} if cools else {})}
            of = out.setdefault(variety, {}).setdefault(kind, {})
            # Several lines at one event: the one that is over last, and how often any of them plays.
            if was := of.get(key):
                chance = round(100 - (100 - was["chance"]) * (100 - entry["chance"]) / 100)
                entry = {**max(was, entry, key=lambda e: e["ms"]), "chance": chance}
            of[key] = entry
    gaps = [dict(t) for t in sorted({tuple(g.items()) for g in gaps})]
    with open(OUT, "w", encoding="utf-8") as f:
        json.dump({"build": ac.BUILD, "varieties": out, "gaps": gaps}, f, separators=(",", ":"))
    print(f"{len(out)} of {len(bosses)} bosses speak, {len(lengths)} sounds measured, {len(gaps)} gaps -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    main()
