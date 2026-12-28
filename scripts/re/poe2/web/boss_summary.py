"""Summarises the cached poe2wiki boss pages (boss_pages.py) as Markdown: per boss its phases, the abilities the page
lists in each, their voice-line cues, and the page's sentences that give a life threshold.

    python scripts/re/poe2/web/boss_summary.py [out.md]      (default: print)

Only names, cues and thresholds are taken (facts the pages state); the descriptions stay in the cache. The output is
the raw material of Agents/docs/poe2-boss-fights-web.md, whose tables add the GrantedEffects each ability is and what
the server does with it.
"""
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import boss_pages  # noqa: E402

THRESHOLD = re.compile(r"(\d+\s*%|\bhalf (?:health|life)\b|\blow life\b|damaged enough|takes? (?:some|enough) damage|"
                       r"losing some life|life gets low)", re.I)
NOT_LIFE = re.compile(r"resist|buildup|movement speed|armour|spirit|drop|conversion|chance|slow|"
                      r"\d+\s*%\s*(?:increased|reduced|more|less)", re.I)


def clean(text):
    text = re.sub(r"\{\{c\|[a-z]+\|([^}]*)\}\}", r"\1", text)
    text = re.sub(r"\[\[(?:[^|\]]*\|)?([^\]]*)\]\]", r"\1", text)
    text = re.sub(r"\{\{(?:il|ql)\|([^}|]*)[^}]*\}\}", r"\1", text)
    text = re.sub(r"<[^>]+>", " ", text)
    text = text.replace("'''", "").replace("''", "")
    return re.sub(r"\s+", " ", text).strip(" -:\"")


def wikitext(title):
    doc = boss_pages.wiki_page(title, offline=True) or {}
    api = doc.get("api") or {}
    return api.get("parse", {}).get("wikitext", {}).get("*")


def table_rows(table):
    """A wikitable's rows as lists of cells (cells on one line split by ||, or one per line)."""
    rows = []
    for chunk in re.split(r"\n\|-[^\n]*", table):
        cells = []
        for line in chunk.splitlines():
            if line.startswith(("{|", "|}", "|+")):
                continue
            if line.startswith(("|", "!")):
                cells += [c.strip() for c in re.split(r"\|\||!!", line[1:])]
            elif cells:
                cells[-1] += "\n" + line
        if cells:
            rows.append(cells)
    return rows


def abilities(text):
    """[(phase, name, cues)] from bullet lists ('''Name''': "cue" - ...) and wikitables (a Skill / Ability column and a
    Cues / Dialogue cues column)."""
    out, phase = [], "fight"
    text = re.split(r"==\s*(?:Version history|Drops|Gallery|Trivia|Lore|Videos|Poem|Voice lines)\s*==", text)[0]
    # Tables first (their phase is the heading before them), then the bullets.
    for m in re.finditer(r"(?:^===+\s*(.+?)\s*===+\s*$)|(\{\|.*?\n\|\})", text, re.M | re.S):
        if m.group(1):
            phase = clean(m.group(1))
            continue
        rows = table_rows(m.group(2))
        caption = re.search(r"^\|\+\s*(.+)$", m.group(2), re.M)
        if not rows:
            continue
        head = [clean(c).lower() for c in rows[0]]
        skill = next((k for k, h in enumerate(head) if h in ("skill", "ability")), None)
        cue = next((k for k, h in enumerate(head) if "cue" in h), None)
        if skill is None:
            continue
        for r in rows[1:]:
            if skill < len(r):
                cues = ""
                if cue is not None and cue < len(r):
                    cues = " / ".join(clean(a or b) for a, b in re.findall(r"\{\{c\|quest\|([^}]*)\}\}|\"\"(.+?)\"\"", r[cue]))
                out.append((clean(caption.group(1)) if caption else phase, clean(r[skill]), cues))
    text = re.sub(r"\{\|.*?\n\|\}", "", text, flags=re.S)
    phase = "fight"
    for line in text.splitlines():
        h = re.match(r"^===+\s*(.+?)\s*===+\s*$", line)
        if h:
            phase = clean(h.group(1))
            continue
        if line.startswith("|+"):
            phase = clean(line[2:])
            continue
        m = re.match(r"^\*+\s*'''(.+?)'''\s*:?\s*(.*)$", line) or re.match(r"^\*+\s*(.+?)\s+-\s+(.*)$", line)
        if m:
            name, rest = clean(m.group(1)), m.group(2)
            cues = re.findall(r"\{\{c\|quest\|([^}]*)\}\}|\"\"(.+?)\"\"", rest)
            cue = " / ".join(clean(a or b) for a, b in cues)
            if not cue:
                q = re.match(r"^\s*[\"“](.+?)[\"”]\s*[-–]", rest)
                cue = clean(q.group(1)) if q else ""
            out.append((phase, name, cue))
            continue
        if line.startswith("|") and "'''" in line and "||" in line:
            cells = [c.strip() for c in line.strip("|").split("||")]
            name = next((clean(c) for c in cells if "'''" in c), None)
            cue = " / ".join(clean(c) for c in re.findall(r"\"\"(.+?)\"\"", line))
            if name:
                out.append((phase, name, cue))
    return out


def thresholds(text):
    text = re.split(r"==\s*(?:Version history|Drops)\s*==", text)[0]
    found = []
    for sentence in re.split(r"(?<=[.!?])\s+|\n", text):
        if THRESHOLD.search(sentence) and not NOT_LIFE.search(sentence) and "|" not in sentence[:2]:
            found.append(clean(sentence)[:220])
    return found


def main():
    lines, seen = [], {}
    for name in boss_pages.boss_names() + ["The King in the Mists (Freythorn)", "Iktab, the Deathlord"]:
        text = wikitext(name)
        if not text or text.lstrip().lower().startswith("#redirect"):
            continue
        # One page for several names (a redirect followed: Geonor, the Putrid Wolf → Count Geonor; the Tavakai forms).
        if text in seen:
            lines.append(f"### {name}\n\nSee {seen[text]} (the same page).\n")
            continue
        seen[text] = name
        rows, limits = abilities(text), thresholds(text)
        if not rows and not limits:
            continue
        lines.append(f"### {name}\n")
        lines.append(f"web:poe2wiki.net/wiki/{name.replace(' ', '_')}\n")
        for t in limits:
            lines.append(f"- threshold: {t}")
        if limits:
            lines.append("")
        if rows:
            lines.append("| Phase | Ability | Cue |")
            lines.append("|---|---|---|")
            for phase, ability, cue in rows:
                lines.append(f"| {phase} | {ability} | {cue} |")
        lines.append("")
    head = ["# PoE2 boss abilities as poe2wiki lists them", "",
            "Generated by `scripts/re/poe2/web/boss_summary.py` from the poe2wiki.net pages `boss_pages.py` cached "
            "(2026-12-05); do not edit by hand. Every row is web:poe2wiki.net (the page under each heading): the "
            "ability's name and phase as the page gives them and its voice-line cues; the lines marked threshold are the "
            "page's own sentences on life thresholds. Which GrantedEffects each ability is, and what the server does "
            "with it, is in [poe2-boss-fights-web.md](poe2-boss-fights-web.md) and the act files. Bosses whose page "
            "lists nothing (stubs) are left out.", ""]
    out = "\n".join(head + lines)
    if len(sys.argv) > 1:
        open(sys.argv[1], "w", encoding="utf-8").write(out)
    else:
        sys.stdout.reconfigure(encoding="utf-8")
        print(out)


if __name__ == "__main__":
    main()
