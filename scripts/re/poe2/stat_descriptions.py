"""The client's English stat descriptions (Metadata .csd files), by stat id.

    python scripts/re/poe2/stat_descriptions.py <stat_id> [...]

A .csd (UTF-16) is a list of blocks:

    description
    	<n> <stat 1> ... <stat n>
    	<count>
    		<range 1> ... <range n> "text with {0} ..." [handlers]
    	lang "German"
    	...

The English lines come before the first `lang`. `descriptions(files)` maps each stat id of a block to the block's
English texts (every line, with its ranges); the texts are the client's own, the authority for what a stat means.
Files come from the Steam bundles through dat.fetch (cached in Tools/re/out/poe2).
"""
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import dat  # noqa: E402

PASSIVE = "data/statdescriptions/passive_skill_stat_descriptions.csd"
GENERAL = "data/statdescriptions/stat_descriptions.csd"

LINE = re.compile(r'^\s*(?P<ranges>(?:\S+\s+)*?)"(?P<text>.*)"(?P<rest>.*)$')


def parse(text):
    """{stat id: [(ranges, text), ...]} of one .csd's English lines."""
    out = {}
    lines = text.splitlines()
    i = 0
    while i < len(lines):
        if lines[i].strip() != "description":
            i += 1
            continue
        i += 1
        head = lines[i].split()
        n = int(head[0])
        stats = head[1:1 + n]
        i += 1
        texts = []
        try:
            count = int(lines[i].strip())
        except ValueError:
            continue
        i += 1
        for _ in range(count):
            m = LINE.match(lines[i])
            if m:
                texts.append((m.group("ranges").strip(), m.group("text").replace("\\n", " / ")))
            i += 1
        for s in stats:
            out.setdefault(s, []).extend(texts)
    return out


def descriptions(files=(PASSIVE, GENERAL)):
    dat.fetch(list(files))
    merged = {}
    for f in files:
        path = dat.cached(f)
        with open(path, "rb") as h:
            raw = h.read()
        for stat, texts in parse(raw.decode("utf-16")).items():
            merged.setdefault(stat, texts)   # the first file (the passives') wins
    return merged


def english(stat, table):
    """One line for a stat: its first English text with the [Tag|Shown] markup reduced to the shown word."""
    texts = table.get(stat)
    if not texts:
        return ""
    t = texts[0][1]
    return re.sub(r"\[([^\]|]+)\|([^\]]+)\]", r"\2", t).replace("[", "").replace("]", "")


if __name__ == "__main__":
    table = descriptions()
    for s in sys.argv[1:]:
        for ranges, text in table.get(s, []):
            print(f"{s}: {ranges} \"{text}\"")
